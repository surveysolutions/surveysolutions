using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using MvvmCross.ViewModels;
using WB.Core.BoundedContexts.Tester.Properties;
using WB.Core.BoundedContexts.Tester.Services;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.GenericSubdomains.Portable.Implementation;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.Infrastructure.HttpServices.HttpClient;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities.Answers;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Core.SharedKernels.Enumerator.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Utils;
using WB.Core.SharedKernels.Enumerator.ViewModels;
using WB.Core.SharedKernels.Questionnaire.Translations;
using WB.Core.SharedKernels.SurveySolutions.Api.Designer;
using WB.Core.SharedKernels.SurveySolutions.ReusableCategories;

namespace WB.Core.BoundedContexts.Tester.ViewModels
{
    public class QuestionnaireDownloadViewModel : MvxNotifyPropertyChanged
    {
        private static long questionnaireVersion;
        private readonly ITesterPrincipal principal;
        private readonly IDesignerApiService designerApiService;
        private readonly ICommandService commandService;
        private readonly IQuestionnaireImportService questionnaireImportService;
        private readonly IViewModelNavigationService viewModelNavigationService;
        private readonly IUserInteractionService userInteractionService;
        private readonly ILogger logger;
        private readonly IExecutedCommandsStorage executedCommandsStorage;
        private readonly IAttachmentContentStorage attachmentContentStorage;
        private readonly IFriendlyErrorMessageService friendlyErrorMessageService;
        private readonly IQuestionnaireStorage questionnaireRepository;

        public QuestionnaireDownloadViewModel(
            ITesterPrincipal principal,
            IDesignerApiService designerApiService,
            ICommandService commandService,
            IQuestionnaireImportService questionnaireImportService,
            IViewModelNavigationService viewModelNavigationService,
            IFriendlyErrorMessageService friendlyErrorMessageService,
            IUserInteractionService userInteractionService,
            ILogger logger,
            IExecutedCommandsStorage executedCommandsStorage,
            IAttachmentContentStorage attachmentContentStorage,
            IQuestionnaireStorage questionnaireRepository)
        {
            this.principal = principal;
            this.designerApiService = designerApiService;
            this.commandService = commandService;
            this.questionnaireImportService = questionnaireImportService;
            this.viewModelNavigationService = viewModelNavigationService;
            this.friendlyErrorMessageService = friendlyErrorMessageService;
            this.userInteractionService = userInteractionService;
            this.logger = logger;
            this.executedCommandsStorage = executedCommandsStorage;
            this.attachmentContentStorage = attachmentContentStorage;
            this.questionnaireRepository = questionnaireRepository;
        }

        public async Task<QuestionnaireIdentity> LoadQuestionnaireAndCreateInterviewAsync(string questionnaireId, string questionnaireTitle,
            IProgress<string> progress, CancellationToken cancellationToken)
        {
            var questionnaireIdentity = await DownloadQuestionnaireWithAllDependenciesAsync(questionnaireId, questionnaireTitle, progress, cancellationToken);
            if (questionnaireIdentity != null)
            {
                await CreateAndOpenInterview(questionnaireIdentity, progress);
            }

            return questionnaireIdentity;
        }

        public void RetainQuestionnaire(QuestionnaireIdentity identity)
            => this.questionnaireImportService.RetainQuestionnaire(identity);

        public void ReleaseQuestionnaire(QuestionnaireIdentity identity)
            => this.questionnaireImportService.ReleaseQuestionnaire(identity);

        public async Task CreateAndOpenInterview(QuestionnaireIdentity questionnaireIdentity, IProgress<string> progress)
        {
            if (principal.CurrentUserIdentity == null)
                principal.UseFakeIdentity();

            var interviewId = await this.CreateInterview(questionnaireIdentity, progress).ConfigureAwait(false);
            var questionnaire = this.questionnaireRepository.GetQuestionnaire(questionnaireIdentity, null);
            if (questionnaire.GetPrefilledEntities().Count == 0)
            {
                await this.viewModelNavigationService.NavigateToInterviewAsync(interviewId.FormatGuid(), null)
                    .ConfigureAwait(false);
            }
            else
            {
                await this.viewModelNavigationService.NavigateToPrefilledQuestionsAsync(interviewId.FormatGuid())
                    .ConfigureAwait(false);
            }
        }

        public async Task<bool> ReloadQuestionnaireAsync(string questionnaireId, string questionnaireTitle,
            Guid currentInterviewId, NavigationIdentity navigationIdentity, IProgress<string> progress, 
            CancellationToken cancellationToken)
        {
            var questionnaireIdentity = await DownloadQuestionnaireWithAllDependenciesAsync(questionnaireId, questionnaireTitle, progress, cancellationToken);
            if (questionnaireIdentity != null)
            {
                var existingInterviewCommands = this.executedCommandsStorage.Get(currentInterviewId);
                var createCommand = existingInterviewCommands.Find(command => command is CreateInterview) as CreateInterview;
                var originalQuestionnaireIdentity = createCommand?.QuestionnaireId;
                var interviewId = Guid.NewGuid();
                Guid? fallbackInterviewId = null;
                var succeeded = false;
                try
                {
                    progress.Report(TesterUIResources.ImportQuestionnaire_CreateInterview);

                    var targetGroup = navigationIdentity.TargetGroup != null
                        ? NavigationIdentity.CreateForGroup(navigationIdentity.TargetGroup)
                        : null;

                    foreach (var existingInterviewCommand in existingInterviewCommands)
                    {
                        if (existingInterviewCommand is CreateInterview createInterview)
                        {
                            createInterview.QuestionnaireId = questionnaireIdentity;
                        }
                        existingInterviewCommand.InterviewId = interviewId;
                        await this.commandService.ExecuteAsync(existingInterviewCommand, cancellationToken: cancellationToken);
                    }

                    succeeded = await this.viewModelNavigationService.NavigateToInterviewAsync(interviewId.FormatGuid(), targetGroup);
                    return succeeded;
                }
                catch (Exception e)
                {
                    logger.Warn("Cant reload questionnaire with data", e);
                    await userInteractionService.AlertAsync(TesterUIResources.ReloadInterviewErrorMessage);
                    fallbackInterviewId = await this.CreateInterview(questionnaireIdentity, progress);
                    succeeded = await this.viewModelNavigationService.NavigateToPrefilledQuestionsAsync(fallbackInterviewId.Value.FormatGuid());
                    this.executedCommandsStorage.Clear(interviewId);
                    return succeeded;
                }
                finally
                {
                    if (succeeded)
                        this.executedCommandsStorage.Clear(currentInterviewId);
                    else
                    {
                        foreach (var command in existingInterviewCommands)
                            command.InterviewId = currentInterviewId;
                        if (createCommand != null)
                            createCommand.QuestionnaireId = originalQuestionnaireIdentity;
                        this.executedCommandsStorage.Clear(interviewId);
                        if (fallbackInterviewId.HasValue)
                            this.executedCommandsStorage.Clear(fallbackInterviewId.Value);
                    }
                }
            }

            return false;
        }

        public async Task<QuestionnaireIdentity> DownloadQuestionnaireWithAllDependenciesAsync(string questionnaireId, string questionnaireTitle,
            IProgress<string> progress, CancellationToken cancellationToken)
        {
            progress.Report(TesterUIResources.ImportQuestionnaire_CheckConnectionToServer);

            try
            {
                var questionnairePackage = await this.DownloadQuestionnaire(questionnaireId, progress, cancellationToken);

                if (questionnairePackage != null)
                {
                    progress.Report(TesterUIResources.ImportQuestionnaire_StoreQuestionnaire);

                    await this.DownloadQuestionnaireAttachments(questionnairePackage, progress, cancellationToken);

                    var dummyQuestionnaireIdentity = GenerateDummyQuestionnaireIdentity(questionnaireId);

                    var translations = await this.designerApiService.GetTranslationsAsync(questionnaireId, cancellationToken);
                    var reusableCategories = await this.designerApiService.GetReusableCategoriesAsync(questionnaireId, cancellationToken);

                    this.StoreQuestionnaireWithNewIdentity(dummyQuestionnaireIdentity, questionnairePackage,
                        translations, reusableCategories, progress);

                    return dummyQuestionnaireIdentity;
                }
            }
            catch (MissingPermissionsException permissionsException)
            {
                await this.userInteractionService.AlertAsync(permissionsException.Message);
            }
            catch (RestException ex)
            {
                if (ex.Type == RestExceptionType.RequestCanceledByUser)
                    return null;

                string errorMessage;
                switch (ex.StatusCode)
                {
                    case HttpStatusCode.Forbidden:
                        errorMessage = string.Format(TesterUIResources.ImportQuestionnaire_Error_Forbidden, questionnaireTitle);
                        break;
                    case HttpStatusCode.PreconditionFailed:
                        errorMessage = String.Format(TesterUIResources.ImportQuestionnaire_Error_PreconditionFailed, questionnaireTitle);
                        break;
                    case HttpStatusCode.NotFound:
                        errorMessage = String.Format(TesterUIResources.ImportQuestionnaire_Error_NotFound, questionnaireTitle);
                        break;
                    default:
                        errorMessage = this.friendlyErrorMessageService.GetFriendlyErrorMessageByRestException(ex);
                        break;
                }

                if (!string.IsNullOrEmpty(errorMessage))
                    await this.userInteractionService.AlertAsync(errorMessage);
                else
                    throw;
            }
            catch (Exception ex)
            {
                this.logger.Error("Import questionnaire exception. ", ex);
            }

            return null;
        }

        // each download gets its own version, so reloading a questionnaire does not replace
        // the document and assembly used by interviews created from the previous download
        private static QuestionnaireIdentity GenerateDummyQuestionnaireIdentity(string questionnaireId)
            => new QuestionnaireIdentity(Guid.Parse(questionnaireId), Interlocked.Increment(ref questionnaireVersion));

        private async Task<Guid> CreateInterview(QuestionnaireIdentity questionnaireIdentity, IProgress<string> progress)
        {
            progress.Report(TesterUIResources.ImportQuestionnaire_CreateInterview);

            var interviewId = Guid.NewGuid();
            
            await this.commandService.ExecuteAsync(new CreateInterview(
                interviewId: interviewId,
                userId: this.principal.CurrentUserIdentity.UserId,
                questionnaireId: questionnaireIdentity,
                answers: new List<InterviewAnswer>(),
                protectedVariables: new List<string>(),
                supervisorId: Guid.NewGuid(),
                interviewerId: Guid.NewGuid(),
                interviewKey: null,
                assignmentId: null,
                isAudioRecordingEnabled:false,
                mode: InterviewMode.CAPI));

            return interviewId;
        }

        private void StoreQuestionnaireWithNewIdentity(QuestionnaireIdentity questionnaireIdentity,
            Questionnaire questionnairePackage, TranslationDto[] translations,
            ReusableCategoriesDto[] reusableCategories, IProgress<string> progress)
        {
            progress.Report(TesterUIResources.ImportQuestionnaire_StoreQuestionnaire);

            var questionnaireDocument = questionnairePackage.Document;
            questionnaireDocument.PublicKey = questionnaireIdentity.QuestionnaireId;

            var supportingAssembly = questionnairePackage.Assembly;

            this.questionnaireImportService.ImportQuestionnaire(questionnaireIdentity, questionnaireDocument, supportingAssembly, translations, reusableCategories);
        }

        private async Task<Questionnaire> DownloadQuestionnaire(string questionnaireId,
            IProgress<string> progress, CancellationToken cancellationToken)
        {
            return await this.designerApiService.GetQuestionnaireAsync(
                questionnaireId: questionnaireId,
                transferProgress: new Progress<TransferProgress>(downloadProgress => progress.Report(string.Format(TesterUIResources.ImportQuestionnaire_DownloadProgress, downloadProgress))),
                token: cancellationToken);
        }

        private async Task DownloadQuestionnaireAttachments(Questionnaire questionnaire,
            IProgress<string> progress, CancellationToken cancellationToken)
        {
            if (questionnaire == null)
                return;

            var attachments = questionnaire.Document.Attachments;

            var requiredAttachments = new HashSet<string>();

            foreach (var attachment in attachments)
            {
                var attachmentContentId = attachment.ContentId;

                var isExistsContent = await this.attachmentContentStorage.ExistsAsync(attachmentContentId);
                if (!isExistsContent)
                {
                    var attachmentContent = await this.designerApiService.GetAttachmentContentAsync(
                        questionnaire.Document.PublicKey.FormatGuid(),
                        attachmentContentId,
                        new Progress<TransferProgress>(downloadProgress
                            => progress.Report(string.Format(
                                TesterUIResources.ImportQuestionnaireAttachments_DownloadProgress, downloadProgress))),
                        token: cancellationToken);

                    await this.attachmentContentStorage.StoreAsync(attachmentContent);
                }

                requiredAttachments.Add(attachment.ContentId);
            }

            foreach (var contentId in await this.attachmentContentStorage.EnumerateCacheAsync())
            {
                if (!requiredAttachments.Contains(contentId))
                    await this.attachmentContentStorage.RemoveAsync(contentId);
            }
        }
    }
}
