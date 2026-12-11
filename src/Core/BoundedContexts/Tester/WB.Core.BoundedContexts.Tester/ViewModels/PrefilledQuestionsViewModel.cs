using System;
using System.Threading;
using System.Threading.Tasks;
using MvvmCross.Commands;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure;
using WB.Core.SharedKernels.Enumerator.ViewModels;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails;

namespace WB.Core.BoundedContexts.Tester.ViewModels
{
    public class PrefilledQuestionsViewModel : BasePrefilledQuestionsViewModel
    {
        private readonly QuestionnaireDownloadViewModel questionnaireDownloader;
        private QuestionnaireIdentity retainedQuestionnaire;
        private string retentionAttemptedForInterview;

        public PrefilledQuestionsViewModel(
            IInterviewViewModelFactory interviewViewModelFactory,
            IQuestionnaireStorage questionnaireRepository,
            IStatefulInterviewRepository interviewRepository,
            IViewModelNavigationService viewModelNavigationService,
            IEnumeratorSettings enumeratorSettings,
            ILogger logger,
            IPrincipal principal,
            ICommandService commandService,
            ICompositeCollectionInflationService compositeCollectionInflationService,
            VibrationViewModel vibrationViewModel,
            QuestionnaireDownloadViewModel questionnaireDownloader)
            : base(
                interviewViewModelFactory,
                questionnaireRepository,
                interviewRepository,
                viewModelNavigationService,
                enumeratorSettings,
                logger,
                principal,
                commandService,
                compositeCollectionInflationService,
                vibrationViewModel)
        {
            this.questionnaireDownloader = questionnaireDownloader;
        }

        public override IMvxCommand ReloadCommand => new MvxAsyncCommand(async () =>
        {
            if (await this.ViewModelNavigationService.NavigateToAsync<TesterInterviewViewModel, InterviewViewModelArgs>(
                new InterviewViewModelArgs
                {
                    InterviewId = this.InterviewId,
                    NavigationIdentity = NavigationIdentity.CreateForCoverScreen()
                }, finishActivityOnSuccess: true))
                this.Dispose();
        });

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
            this.questionnaireDownloader.RetainQuestionnaire(this.retainedQuestionnaire);
        }

        public override void Dispose()
        {
            base.Dispose();
            if (this.retainedQuestionnaire == null) return;
            this.questionnaireDownloader.ReleaseQuestionnaire(this.retainedQuestionnaire);
            this.retainedQuestionnaire = null;
        }

        public IMvxAsyncCommand ReloadQuestionnaireCommand => new MvxAsyncCommand(this.ReloadQuestionnaire, () => !this.IsInProgress);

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

                bool succeeded = await this.questionnaireDownloader.ReloadQuestionnaireAsync(
                    questionnaireId, this.QuestionnaireTitle, interview.Id, new NavigationIdentity() { TargetScreen = ScreenType.Identifying}, 
                    new Progress<string>(), CancellationToken.None);

                if (!succeeded) return;

                this.Dispose();
            }
            finally
            {
                this.IsInProgress = false;
            }
        }

        public IMvxCommand NavigateToDashboardCommand => new MvxAsyncCommand(async () =>
        {
            if (await this.ViewModelNavigationService.NavigateToDashboardAsync())
                this.Dispose();
        });
        public IMvxCommand NavigateToSettingsCommand => new MvxCommand(this.ViewModelNavigationService.NavigateToSettings);
        public IMvxCommand SignOutCommand => new MvxAsyncCommand(async () =>
        {
            if (await this.ViewModelNavigationService.SignOutAndNavigateToLoginAsync())
                this.Dispose();
        });
    }
}
