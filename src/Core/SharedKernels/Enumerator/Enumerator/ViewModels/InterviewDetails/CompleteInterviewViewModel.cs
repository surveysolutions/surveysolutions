using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MvvmCross;
using MvvmCross.Base;
using MvvmCross.Commands;
using MvvmCross.Plugin.Messenger;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Exceptions;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Core.SharedKernels.Enumerator.Properties;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails.Groups;

namespace WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails
{
    public class CompleteInterviewViewModel : BaseViewModel
    {
        protected readonly IViewModelNavigationService viewModelNavigationService;
        
        private readonly ICommandService commandService;
        protected readonly IEntitiesListViewModelFactory entitiesListViewModelFactory;
        private readonly ILastCompletionComments lastCompletionComments;
        protected readonly IPrincipal principal;
        
        protected readonly IStatefulInterviewRepository interviewRepository;
        protected readonly IQuestionnaireStorage questionnaireRepository;

        protected readonly IMvxMessenger Messenger;
        
        public InterviewStateViewModel InterviewState { get; set; }
        public DynamicTextViewModel Name { get; }
        public string CompleteScreenTitle { get; set; }
        
        protected CriticalityLevel? CriticalityLevel = null;
        
        public bool IsAllOk => Tabs.All(t => t.Items.Count == 0);
        
        public CompleteInterviewViewModel(
            IViewModelNavigationService viewModelNavigationService,
            ICommandService commandService,
            IPrincipal principal,
            IEntitiesListViewModelFactory entitiesListViewModelFactory,
            ILastCompletionComments lastCompletionComments,
            InterviewStateViewModel interviewState,
            DynamicTextViewModel dynamicTextViewModel,
            IStatefulInterviewRepository interviewRepository, 
            IQuestionnaireStorage questionnaireRepository,
            ILogger logger)
        {
            Messenger = Mvx.IoCProvider.GetSingleton<IMvxMessenger>();
            this.viewModelNavigationService = viewModelNavigationService;
            this.commandService = commandService;
            this.principal = principal;
            this.entitiesListViewModelFactory = entitiesListViewModelFactory;
            this.lastCompletionComments = lastCompletionComments;

            this.interviewRepository = interviewRepository;
            this.questionnaireRepository = questionnaireRepository;
            this.InterviewState = interviewState;
            this.Name = dynamicTextViewModel;
            this.Logger = logger;
        }

        protected readonly ILogger Logger;
        protected Guid InterviewId { set; get; }

        public virtual void Configure(string interviewId, NavigationState navigationState)
        {
            RunConfiguration(interviewId, navigationState);
        }

        protected void RunConfiguration(string interviewId, NavigationState navigationState, bool forSupervisor = false)
        {
            if (interviewId == null) throw new ArgumentNullException(nameof(interviewId));
            this.InterviewId = Guid.Parse(interviewId);
            this.currentInterviewId = interviewId;
            this.currentNavigationState = navigationState;

            var previousTabs = this.Tabs;

            // Fast synchronous setup: just enough to show the screen immediately.
            // All expensive interview traversals are deferred to the background task below.
            this.Name.InitAsStatic(UIResources.Interview_Complete_Screen_Title);

            var interview = this.interviewRepository.Get(interviewId);
            var interviewKey = interview?.GetInterviewKey()?.ToString();
            this.CompleteScreenTitle = string.Format(UIResources.Interview_Complete_Title, interviewKey);

            this.Tabs = new List<TabViewModel>
            {
                new TabViewModel
                {
                    Title  = UIResources.Interview_Complete_Tab_Title_Critical,
                    Items = new(),
                    TabContent = CompleteTabContent.CriticalError,
                    Total = 0,
                },
                new TabViewModel
                {
                    Title  = UIResources.Interview_Complete_Tab_Title_WithErrors,
                    Items = new(),
                    TabContent = CompleteTabContent.Error,
                    Total = 0,
                },
                new TabViewModel
                {
                    Title  = UIResources.Interview_Complete_Tab_Title_Unanswered,
                    Items = new(),
                    TabContent = CompleteTabContent.Unanswered,
                    Total = 0,
                },
            };

            previousTabs?.ForEach(t => t.Dispose());
            previousTabs?.DisposeIfDisposable();

            this.Comment = lastCompletionComments.Get(this.InterviewId);
            this.CommentLabel = UIResources.Interview_Complete_Note_For_Supervisor;
            this.AnsweredCount = 0;
            this.UnansweredCount = 0;
            this.ErrorsCount = 0;
            this.EntitiesWithErrorsDescription = string.Empty;
            this.HasCriticalIssues = false;
            this.CompleteButtonComment = string.Empty;
            this.LoadingErrorMessage = string.Empty;
            this.HasLoadingError = false;
            this.IsCompletionAllowed = false;
            this.IsLoading = true;
            RaisePropertyChanged(nameof(Tabs));
            RaisePropertyChanged(nameof(AnsweredCount));
            RaisePropertyChanged(nameof(UnansweredCount));
            RaisePropertyChanged(nameof(ErrorsCount));
            RaisePropertyChanged(nameof(EntitiesWithErrorsDescription));
            RaisePropertyChanged(nameof(IsAllOk));

            // IsLoading is true by default — the screen opens immediately with a loading indicator.
            // Load counts and entity lists on a background thread.
            _loadingCts?.Cancel();
            _loadingCts?.Dispose();
            _loadingCts = new CancellationTokenSource();
            var loadVersion = Interlocked.Increment(ref this.activeLoadVersion);
            var cancellationToken = _loadingCts.Token;
            var loadingTask = LoadDataForDisplayWithErrorHandlingAsync(interviewId, navigationState, forSupervisor, loadVersion, cancellationToken);
            loadingTask.ContinueWith(t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        /// <summary>
        /// Loads all expensive interview data (state counts, entity lists) on the calling (background) thread,
        /// then pushes UI updates onto the main thread.
        /// Subclasses can override to add extra loading steps (e.g. supervisor counts, criticality).
        /// </summary>
        private async Task LoadDataForDisplayWithErrorHandlingAsync(string interviewId, NavigationState navigationState, bool forSupervisor, int loadVersion, CancellationToken cancellationToken)
        {
            try
            {
                await LoadDataForDisplayAsync(interviewId, navigationState, forSupervisor, loadVersion, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // User navigated away before loading finished — expected, nothing to do.
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to load complete screen data", ex);
                var loadingErrorMessage = string.IsNullOrWhiteSpace(ex.Message)
                    ? $"{UIResources.Interview_Complete_Screen_Title}: {EnumeratorUIResources.UnexpectedException}"
                    : $"{UIResources.Interview_Complete_Screen_Title}: {ex.Message}";
                await InvokeOnMainThreadAsync(() =>
                {
                    if (ShouldSkipLoadUpdate(loadVersion, cancellationToken)) return;
                    LoadingErrorMessage = loadingErrorMessage;
                    HasLoadingError = true;
                    IsCompletionAllowed = false;
                    IsLoading = false;
                    RaisePropertyChanged(nameof(IsAllOk));
                });
            }
        }

        protected virtual async Task LoadDataForDisplayAsync(string interviewId, NavigationState navigationState, bool forSupervisor = false, int loadVersion = 0, CancellationToken cancellationToken = default)
        {
            List<EntityWithErrorsViewModel> unansweredQuestions = null;
            List<EntityWithErrorsViewModel> entitiesWithErrors = null;
            var itemsTransferredToTabs = false;

            try
            {
                if (ShouldSkipLoadUpdate(loadVersion, cancellationToken)) return;
                var interviewStateData = await LoadInterviewStateDataAsync(interviewId, loadVersion, cancellationToken);
                if (interviewStateData == null) return;

                var loadData = await Task.Run(
                    () => LoadBaseTabData(interviewId, navigationState, forSupervisor, interviewStateData, loadVersion, cancellationToken),
                    cancellationToken);
                if (loadData == null) return;
                unansweredQuestions = loadData.UnansweredQuestions;
                entitiesWithErrors = loadData.EntitiesWithErrors;

                // --- Marshal UI updates to main thread ---
                await InvokeOnMainThreadAsync(() =>
                {
                    if (ShouldSkipLoadUpdate(loadVersion, cancellationToken))
                        return;

                    this.CompleteStatus = loadData.Status;
                    this.AnsweredCount = loadData.AnsweredCount;
                    this.UnansweredCount = loadData.UnansweredCount;
                    this.ErrorsCount = loadData.ErrorsCount;
                    this.EntitiesWithErrorsDescription = loadData.ErrorsDescription;

                    var errorsTab = this.Tabs.First(t => t.TabContent == CompleteTabContent.Error);
                    errorsTab.Items.AddRange(entitiesWithErrors);
                    errorsTab.Total = loadData.ErrorsTotal;

                    var unansweredTab = this.Tabs.First(t => t.TabContent == CompleteTabContent.Unanswered);
                    unansweredTab.Items.AddRange(unansweredQuestions);
                    unansweredTab.Total = loadData.UnansweredTotal;

                    itemsTransferredToTabs = true;

                    RaisePropertyChanged(nameof(AnsweredCount));
                    RaisePropertyChanged(nameof(UnansweredCount));
                    RaisePropertyChanged(nameof(ErrorsCount));
                    RaisePropertyChanged(nameof(EntitiesWithErrorsDescription));
                    RaisePropertyChanged(nameof(Tabs));
                    RaisePropertyChanged(nameof(IsAllOk));
                });

                cancellationToken.ThrowIfCancellationRequested();
                if (ShouldSkipLoadUpdate(loadVersion, cancellationToken)) return;
                await Task.Run(
                    () => OnTabDataLoadedAsync(interviewId, navigationState, loadVersion, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (!itemsTransferredToTabs)
                {
                    entitiesWithErrors?.ForEach(vm => vm.DisposeIfDisposable());
                    unansweredQuestions?.ForEach(vm => vm.DisposeIfDisposable());
                }
            }
        }

        private async Task<InterviewStateData> LoadInterviewStateDataAsync(string interviewId, int loadVersion, CancellationToken cancellationToken)
        {
            GroupStatus status = default;
            int answeredCount = 0;
            int unansweredCount = 0;
            int errorsCount = 0;

            await InvokeOnMainThreadAsync(() =>
            {
                if (ShouldSkipLoadUpdate(loadVersion, cancellationToken))
                    return;

                this.InterviewState.Init(interviewId, null);
                status = InterviewState.Status;
                var questionsCount = InterviewState.QuestionsCount;
                answeredCount = InterviewState.AnsweredQuestionsCount;
                unansweredCount = questionsCount - answeredCount;
                errorsCount = InterviewState.InvalidAnswersCount;
            });

            return ShouldSkipLoadUpdate(loadVersion, cancellationToken)
                ? null
                : new InterviewStateData(status, answeredCount, unansweredCount, errorsCount);
        }

        private LoadDataResult LoadBaseTabData(string interviewId, NavigationState navigationState, bool forSupervisor, InterviewStateData interviewStateData, int loadVersion, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ShouldSkipLoadUpdate(loadVersion, cancellationToken))
                return null;

            cancellationToken.ThrowIfCancellationRequested();
            var topUnansweredResult = this.entitiesListViewModelFactory.GetTopUnansweredQuestions(interviewId, navigationState, forSupervisor);
            var unansweredQuestions = topUnansweredResult.Entities.ToList();

            cancellationToken.ThrowIfCancellationRequested();
            var topErrorsResult = this.entitiesListViewModelFactory.GetTopEntitiesWithErrors(interviewId, navigationState, forSupervisor);
            var entitiesWithErrors = topErrorsResult.Entities.ToList();

            return new LoadDataResult(
                interviewStateData.Status,
                interviewStateData.AnsweredCount,
                interviewStateData.UnansweredCount,
                interviewStateData.ErrorsCount,
                UIResources.Interview_Complete_Entities_With_Errors + " " + MoreThan(interviewStateData.ErrorsCount),
                topErrorsResult.Total,
                topUnansweredResult.Total,
                entitiesWithErrors,
                unansweredQuestions);
        }

        /// <summary>
        /// Called after the base tab data (counts, entity lists) has been loaded and pushed to the UI.
        /// Base implementation marks loading complete and computes completion eligibility.
        /// Subclasses override to add criticality, supervisor-specific counts, etc.
        /// </summary>
        protected virtual async Task OnTabDataLoadedAsync(string interviewId, NavigationState navigationState, int loadVersion, CancellationToken cancellationToken)
        {
            await InvokeOnMainThreadAsync(() =>
            {
                if (ShouldSkipLoadUpdate(loadVersion, cancellationToken)) return;

                IsCompletionAllowed = CalculateIsCompletionAllowed();
                IsLoading = false;
                RaisePropertyChanged(nameof(IsAllOk));
            });
        }

        public List<TabViewModel> Tabs { get; set; } = new();
        
        public int AnsweredCount { get; set; }

        public int UnansweredCount { get; set; }

        public int ErrorsCount { get; set; }

        public string EntitiesWithErrorsDescription { get; protected set; }

        public bool CanSwitchToWebMode
        {
            get => canSwitchToWebMode;
            set => this.RaiseAndSetIfChanged(ref this.canSwitchToWebMode, value);
        }

        public bool HasLoadingError
        {
            get => hasLoadingError;
            set
            {
                if (!SetProperty(ref hasLoadingError, value))
                    return;

                retryLoadCommand?.RaiseCanExecuteChanged();
            }
        }

        public string LoadingErrorMessage
        {
            get => loadingErrorMessage;
            set => SetProperty(ref loadingErrorMessage, value);
        }

        public IMvxCommand RetryLoadCommand =>
            retryLoadCommand ??= new MvxCommand(() =>
            {
                if (string.IsNullOrWhiteSpace(currentInterviewId) || currentNavigationState == null)
                    return;

                Configure(currentInterviewId, currentNavigationState);
            }, () => HasLoadingError && !IsLoading);

        public virtual bool RequestWebInterview
        {
            get => requestWebInterview;
            set => this.RaiseAndSetIfChanged(ref this.requestWebInterview, value);
        }

        private bool isLoading = true;
        public bool IsLoading
        {
            get => isLoading;
            set
            {
                if (value == this.isLoading)
                    return;

                this.RaiseAndSetIfChanged(ref this.isLoading, value);
                retryLoadCommand?.RaiseCanExecuteChanged();
            }
        }

        private GroupStatus completeStatus;
        public GroupStatus CompleteStatus
        {
            get => completeStatus;
            set => this.RaiseAndSetIfChanged(ref this.completeStatus, value);
        }

        public string WebInterviewUrl { get; set; }


        private IMvxAsyncCommand completeInterviewCommand;
        public IMvxAsyncCommand CompleteInterviewCommand
        {
            get
            {
                return this.completeInterviewCommand ??= new MvxAsyncCommand(async () =>
                    await this.CompleteInterviewAsync(), () => !WasThisInterviewCompleted && IsCompletionAllowed);
            }
        }

        public virtual string Comment
        {
            get => comment;
            set
            {
                comment = value;
                this.lastCompletionComments.Store(this.InterviewId, value);
            }
        }

        public string CommentLabel { get; protected set; }

        public string CompleteButtonComment
        {
            get => completeButtonComment;
            protected set
            {
                if (value == completeButtonComment) return;
                completeButtonComment = value;
                RaisePropertyChanged(() => CompleteButtonComment);
            }
        }

        private bool wasThisInterviewCompleted = false;
        public bool WasThisInterviewCompleted
        {
            get => this.wasThisInterviewCompleted;
            set => this.RaiseAndSetIfChanged(ref this.wasThisInterviewCompleted, value);
        }

        public bool IsCompletionAllowed
        {
            get => isCompletionAllowed;
            set
            {
                if (value == isCompletionAllowed) 
                    return;
                isCompletionAllowed = value;
                RaisePropertyChanged(() => IsCompletionAllowed);
                RaisePropertyChanged(() => CompleteInterviewCommand);
                RaisePropertyChanged(() => CompleteStatus);
            }
        }

        private string comment;
        private bool requestWebInterview;
        private bool canSwitchToWebMode;
        private CancellationTokenSource _loadingCts;
        private string currentInterviewId;
        private NavigationState currentNavigationState;
        private int activeLoadVersion;
        protected bool isDisposed;
        private bool isCompletionAllowed;
        private bool hasLoadingError;
        private string loadingErrorMessage;
        private MvxCommand retryLoadCommand;
        
        private bool hasCriticalIssues;
        private string completeButtonComment;

        public bool HasCriticalIssues
        {
            get => hasCriticalIssues;
            set => SetProperty(ref hasCriticalIssues, value);
        }
        
        protected virtual bool CalculateIsCompletionAllowed()
        {
            return true;
        }

        protected bool ShouldSkipLoadUpdate(int loadVersion, CancellationToken cancellationToken) =>
            isDisposed || cancellationToken.IsCancellationRequested || loadVersion != this.activeLoadVersion;

        private sealed class InterviewStateData(GroupStatus status, int answeredCount, int unansweredCount, int errorsCount)
        {
            public GroupStatus Status { get; } = status;
            public int AnsweredCount { get; } = answeredCount;
            public int UnansweredCount { get; } = unansweredCount;
            public int ErrorsCount { get; } = errorsCount;
        }

        private sealed class LoadDataResult
        {
            public LoadDataResult(
                GroupStatus status,
                int answeredCount,
                int unansweredCount,
                int errorsCount,
                string errorsDescription,
                int errorsTotal,
                int unansweredTotal,
                List<EntityWithErrorsViewModel> entitiesWithErrors,
                List<EntityWithErrorsViewModel> unansweredQuestions)
            {
                Status = status;
                AnsweredCount = answeredCount;
                UnansweredCount = unansweredCount;
                ErrorsCount = errorsCount;
                ErrorsDescription = errorsDescription;
                ErrorsTotal = errorsTotal;
                UnansweredTotal = unansweredTotal;
                EntitiesWithErrors = entitiesWithErrors;
                UnansweredQuestions = unansweredQuestions;
            }

            public GroupStatus Status { get; }
            public int AnsweredCount { get; }
            public int UnansweredCount { get; }
            public int ErrorsCount { get; }
            public string ErrorsDescription { get; }
            public int ErrorsTotal { get; }
            public int UnansweredTotal { get; }
            public List<EntityWithErrorsViewModel> EntitiesWithErrors { get; }
            public List<EntityWithErrorsViewModel> UnansweredQuestions { get; }
        }

        protected async Task CollectCriticalityInfo(string interviewId, NavigationState navigationState, int loadVersion, CancellationToken cancellationToken)
        {
            List<EntityWithErrorsViewModel> topFailedCriticalRules = null;
            List<EntityWithErrorsViewModel> topUnansweredCriticalQuestions = null;
            var criticalItemsTransferred = false;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var topFailedCriticalRulesInfo = this.entitiesListViewModelFactory.GetTopFailedCriticalRules(interviewId, navigationState);
                topFailedCriticalRules = topFailedCriticalRulesInfo.Entities.ToList();

                cancellationToken.ThrowIfCancellationRequested();
                var topUnansweredCriticalQuestionsInfo = this.entitiesListViewModelFactory.GetTopUnansweredCriticalQuestions(interviewId, navigationState);
                topUnansweredCriticalQuestions = topUnansweredCriticalQuestionsInfo.Entities.ToList();
                cancellationToken.ThrowIfCancellationRequested();

                await InvokeOnMainThreadAsync(() =>
                {
                    if (ShouldSkipLoadUpdate(loadVersion, cancellationToken))
                        return;

                    var tabViewModel = Tabs.First(t => t.TabContent == CompleteTabContent.CriticalError);
                    if (topFailedCriticalRules.Count > 0)
                    {
                        var takeCount = Math.Max(0, entitiesListViewModelFactory.MaxNumberOfEntities - tabViewModel.Items.Count);
                        tabViewModel.Items.AddRange(topFailedCriticalRules.Take(takeCount));
                        tabViewModel.Total += topFailedCriticalRulesInfo.Total;
                    }

                    if (topUnansweredCriticalQuestions.Count > 0)
                    {
                        var takeCount = Math.Max(0, entitiesListViewModelFactory.MaxNumberOfEntities - tabViewModel.Items.Count);
                        tabViewModel.Items.AddRange(topUnansweredCriticalQuestions.Take(takeCount));
                        tabViewModel.Total += topUnansweredCriticalQuestionsInfo.Total;
                    }

                    criticalItemsTransferred = true;

                    HasCriticalIssues = topUnansweredCriticalQuestions.Count > 0 || topFailedCriticalRules.Count > 0;
                    if (HasCriticalIssues)
                    {
                        CompleteStatus = GroupStatus.CompletedInvalid;

                        if (CriticalityLevel == SharedKernels.DataCollection.ValueObjects.Interview.CriticalityLevel.Warn)
                        {
                            this.CompleteButtonComment = UIResources.Interview_Complete_Note_For_Supervisor_with_Criticality;
                        }
                        else
                        {
                            this.CompleteButtonComment = UIResources.Interview_Complete_CriticalIssues_Instrunction;
                        }
                    }

                    IsCompletionAllowed = CalculateIsCompletionAllowed();
                    RaisePropertyChanged(nameof(IsAllOk));
                    IsLoading = false;
                });
            }
            finally
            {
                if (!criticalItemsTransferred)
                {
                    topFailedCriticalRules?.ForEach(vm => vm.DisposeIfDisposable());
                    topUnansweredCriticalQuestions?.ForEach(vm => vm.DisposeIfDisposable());
                }
            }
        }
        
        protected virtual async Task CompleteInterviewAsync()
        {
            if (!this.IsCompletionAllowed)
                return;
            
            if (this.WasThisInterviewCompleted)
                return;
            
            this.WasThisInterviewCompleted = true;
            await this.commandService.WaitPendingCommandsAsync();

            ICommand completeInterview = this.RequestWebInterview
            ? new ChangeInterviewModeCommand(
                interviewId: this.InterviewId,
                userId: this.principal.CurrentUserIdentity.UserId,
                InterviewMode.CAWI,
                comment: this.Comment)
            : new CompleteInterviewCommand(
                interviewId: this.InterviewId,
                userId: this.principal.CurrentUserIdentity.UserId,
                comment: this.Comment,
                criticalityLevel: CriticalityLevel);

            try
            {
                await this.commandService.ExecuteAsync(completeInterview);
            }
            catch (InterviewException e)
            {
                Logger.Warn("Interview has unexpected status", e);
            }

            await this.CloseInterviewAfterComplete(this.RequestWebInterview);
        }
        
        public bool HasCriticalFeature(string interviewId)
        {
            var interview = this.interviewRepository.GetOrThrow(interviewId);
            var questionnaire = questionnaireRepository.GetQuestionnaireOrThrow(interview.QuestionnaireIdentity, null);
            return questionnaire.DoesSupportCriticality();
        }

        protected virtual async Task CloseInterviewAfterComplete(bool switchInterviewToCawiMode)
        {
            await this.viewModelNavigationService.NavigateFromInterviewAsync(this.InterviewId.ToString());
            Dispose();
            Messenger.Publish(new InterviewCompletedMessage(this));
        }

        public override void Dispose()
        {
            if (isDisposed)
                return;

            isDisposed = true;

            _loadingCts?.Cancel();
            _loadingCts?.Dispose();
            _loadingCts = null;
            
            Name?.Dispose();
            InterviewState?.DisposeIfDisposable();
            Tabs?.ForEach(t => t.Dispose());
            Tabs?.DisposeIfDisposable();
            
            base.Dispose();
        }

        protected string MoreThan(int count)
            => count >= this.entitiesListViewModelFactory.MaxNumberOfEntities 
                ? this.entitiesListViewModelFactory.MaxNumberOfEntities + "+" 
                : count.ToString();
    }
}
