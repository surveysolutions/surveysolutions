using System;
using System.Threading;
using System.Threading.Tasks;
using MvvmCross.Commands;
using WB.Core.BoundedContexts.Tester.Services;
using WB.Core.BoundedContexts.Tester.Views;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.ViewModels;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails.Groups;

namespace WB.Core.BoundedContexts.Tester.ViewModels
{
    public class TesterInterviewViewModel : BaseInterviewViewModel
    {
        private readonly ITesterPrincipal testerPrincipal;
        private QuestionnaireDownloadViewModel QuestionnaireDownloader { get; }
        private QuestionnaireIdentity retainedQuestionnaire;
        private string retentionAttemptedForInterview;

        public TesterInterviewViewModel(
            ITesterPrincipal testerPrincipal,
            IQuestionnaireStorage questionnaireRepository,
            IStatefulInterviewRepository interviewRepository,
            SideBarSectionsViewModel sectionsViewModel,
            BreadCrumbsViewModel breadCrumbsViewModel,
            NavigationState navigationState,
            AnswerNotifier answerNotifier,
            IViewModelNavigationService viewModelNavigationService,
            GroupStateViewModel groupState,
            InterviewStateViewModel interviewState,
            CoverStateViewModel coverState,
            IInterviewViewModelFactory interviewViewModelFactory,
            ICommandService commandService,
            VibrationViewModel vibrationViewModel,
            IEnumeratorSettings enumeratorSettings,
            QuestionnaireDownloadViewModel questionnaireDownloader)
            : base(questionnaireRepository, interviewRepository, sectionsViewModel,
                breadCrumbsViewModel, navigationState, answerNotifier, groupState, interviewState, coverState, testerPrincipal, viewModelNavigationService,
                interviewViewModelFactory, commandService, vibrationViewModel, enumeratorSettings)
        {
            this.testerPrincipal = testerPrincipal;
            this.QuestionnaireDownloader = questionnaireDownloader;
            
            if (testerPrincipal.CurrentUserIdentity == null)
                testerPrincipal.UseFakeIdentity();
        }

        public bool IsRealUserAuthenticated => testerPrincipal.IsAuthenticated && !testerPrincipal.IsFakeIdentity;

        public override void Prepare(InterviewViewModelArgs parameter)
        {
            base.Prepare(parameter);
            this.RetainQuestionnaire();
        }

        public override async Task Initialize()
        {
            this.RetainQuestionnaire();
            await base.Initialize();
        }

        private void RetainQuestionnaire()
        {
            if (this.retainedQuestionnaire != null || this.InterviewId == null ||
                this.retentionAttemptedForInterview == this.InterviewId) return;
            this.retentionAttemptedForInterview = this.InterviewId;
            var interview = this.interviewRepository.Get(this.InterviewId);
            if (interview == null) return;
            this.retainedQuestionnaire = interview.QuestionnaireIdentity;
            this.QuestionnaireDownloader.RetainQuestionnaire(this.retainedQuestionnaire);
        }

        public override void Dispose()
        {
            base.Dispose();
            if (this.retainedQuestionnaire == null) return;
            this.QuestionnaireDownloader.ReleaseQuestionnaire(this.retainedQuestionnaire);
            this.retainedQuestionnaire = null;
        }
        
        public override IMvxCommand ReloadCommand => new MvxAsyncCommand(async () =>
        {
            if (await this.ViewModelNavigationService.NavigateToAsync<TesterInterviewViewModel, InterviewViewModelArgs>(
                new InterviewViewModelArgs
                {
                    InterviewId = this.InterviewId,
                    NavigationIdentity = this.NavigationState.CurrentNavigationIdentity
                }, finishActivityOnSuccess: true))
                this.Dispose();
        });

        public IMvxAsyncCommand ReloadQuestionnaireCommand => new MvxAsyncCommand(this.ReloadQuestionnaire, () => !this.IsInProgress);

        public IMvxAsyncCommand NavigateToAnonymousQuestionnairesCommand => new MvxAsyncCommand(async () =>
        {
            if (await this.ViewModelNavigationService.NavigateToAsync<AnonymousQuestionnairesViewModel>())
                this.Dispose();
        });

        public override async Task NavigateBack()
        {
            if (await this.ViewModelNavigationService.NavigateToDashboardAsync())
                this.Dispose();
        }

        private async Task ReloadQuestionnaire()
        {
            if (this.IsInProgress) return;

            this.IsInProgress = true;
            try
            {
                var interview = this.interviewRepository.Get(this.InterviewId);
                if (interview == null)
                {
                    if (await this.ViewModelNavigationService.NavigateToDashboardAsync())
                        this.Dispose();
                    return;
                }

                string questionnaireId = interview.QuestionnaireIdentity.QuestionnaireId.FormatGuid();

                bool succeeded = await this.QuestionnaireDownloader.ReloadQuestionnaireAsync(
                    questionnaireId, this.QuestionnaireTitle, interview.Id, this.NavigationState.CurrentNavigationIdentity,
                    new Progress<string>(), CancellationToken.None);

                if (!succeeded) return;

                this.Dispose();
            }
            finally
            {
                this.IsInProgress = false;
            }
        }
        
        protected override BaseViewModel UpdateCurrentScreenViewModel(ScreenChangedEventArgs eventArgs)
        {
            switch (this.NavigationState.CurrentScreenType)
            {
                case ScreenType.Complete:
                    var completeInterviewViewModel = this.interviewViewModelFactory.GetNew<TesterCompleteInterviewViewModel>();
                    completeInterviewViewModel.Configure(this.InterviewId, this.NavigationState);
                    return completeInterviewViewModel;
                default:
                    return base.UpdateCurrentScreenViewModel(eventArgs);
            }
        }
    }
}
