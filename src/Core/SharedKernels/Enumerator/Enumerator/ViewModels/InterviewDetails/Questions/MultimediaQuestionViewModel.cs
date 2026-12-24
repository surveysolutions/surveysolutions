using System;
using System.IO;
using System.Threading.Tasks;
using MvvmCross.Commands;
using MvvmCross.ViewModels;
using WB.Core.Infrastructure.FileSystem;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Events.Interview;
using WB.Core.SharedKernels.DataCollection.Exceptions;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.Utils;
using WB.Core.SharedKernels.Enumerator.Implementation.Services;
using WB.Core.SharedKernels.Enumerator.Properties;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure;
using WB.Core.SharedKernels.Enumerator.Utils;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails.Questions.State;
using Xamarin.Essentials;
using Identity = WB.Core.SharedKernels.DataCollection.Identity;
using WB.Core.GenericSubdomains.Portable.Services;

namespace WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails.Questions
{
    public class MultimediaQuestionViewModel : MvxNotifyPropertyChanged,
        IInterviewEntityViewModel,
        IViewModelEventHandler<AnswersRemoved>,
        ICompositeQuestion,
        IDisposable
    {
        private readonly Guid userId;
        private readonly IStatefulInterviewRepository interviewRepository;
        private readonly IQuestionnaireStorage questionnaireStorage;
        private readonly IPictureChooser pictureChooser;
        private readonly IUserInteractionService userInteractionService;
        private readonly IInterviewFileStorage imageFileStorage;
        private readonly IViewModelEventRegistry eventRegistry;
        private readonly IViewModelNavigationService viewModelNavigationService;
        private readonly ILogger logger;
        private Guid interviewId;
        private Identity questionIdentity;
        private string variableName;
        private byte[] answer;

        public MultimediaQuestionViewModel(
            IPrincipal principal,
            IStatefulInterviewRepository interviewRepository,
            IImageFileStorage imageFileStorage,
            IViewModelEventRegistry eventRegistry,
            IQuestionnaireStorage questionnaireStorage,
            IPictureChooser pictureChooser,
            IUserInteractionService userInteractionService,
            IViewModelNavigationService viewModelNavigationService,
            QuestionStateViewModel<PictureQuestionAnswered> questionStateViewModel,
            QuestionInstructionViewModel instructionViewModel,
            AnsweringViewModel answering,
            IFileSystemAccessor fileSystemAccessor,
            ILogger logger
            )
        {
            this.userId = principal.CurrentUserIdentity.UserId;
            this.interviewRepository = interviewRepository;
            this.imageFileStorage = imageFileStorage;
            this.eventRegistry = eventRegistry;
            this.questionnaireStorage = questionnaireStorage;
            this.pictureChooser = pictureChooser;
            this.userInteractionService = userInteractionService;
            this.questionState = questionStateViewModel;
            this.fileSystemAccessor = fileSystemAccessor;
            this.InstructionViewModel = instructionViewModel;
            this.Answering = answering;
            this.viewModelNavigationService = viewModelNavigationService;
            this.logger = logger;
        }

        public AnsweringViewModel Answering { get; }

        public string AnswerFileName { get; set; }
        public byte[] Answer
        {
            get => this.answer;
            set
            {
                this.answer = value;
                this.RaisePropertyChanged();
            }
        }

        public Identity Identity => this.questionIdentity;
        public IMvxAsyncCommand RequestAnswerCommand => new MvxAsyncCommand(this.RequestAnswerAsync);
        public IMvxAsyncCommand RemoveAnswerCommand => new MvxAsyncCommand(this.RemoveAnswerAsync);

        public IMvxAsyncCommand ShowPhotoView => new MvxAsyncCommand(async ()=> 
        {
            if (this.Answer?.Length > 0)
            {
                await this.viewModelNavigationService.NavigateToAsync<PhotoViewViewModel, PhotoViewViewModelArgs>(
                    new PhotoViewViewModelArgs
                    {
                        InterviewId = this.interviewId,
                        FileName = this.AnswerFileName
                    });
            }
        });

        public QuestionInstructionViewModel InstructionViewModel { get; }

        private readonly QuestionStateViewModel<PictureQuestionAnswered> questionState;
        private readonly IFileSystemAccessor fileSystemAccessor;
        public bool IsSignature { get; private set; }
        public IQuestionStateViewModel QuestionState => this.questionState;

        public void Init(string interviewId, 
            Identity entityIdentity, 
            NavigationState navigationState)
        {
            this.questionState.Init(interviewId, entityIdentity, navigationState);
            this.InstructionViewModel.Init(interviewId, entityIdentity, navigationState);
            this.questionIdentity = entityIdentity;

            IStatefulInterview interview = this.interviewRepository.Get(interviewId);
            this.interviewId = interview.Id;

            var questionnaire = this.questionnaireStorage.GetQuestionnaire(interview.QuestionnaireIdentity, interview.Language);
            this.variableName = questionnaire.GetQuestionVariableName(entityIdentity.Id);
            this.IsSignature = questionnaire.IsSignature(entityIdentity.Id);
            var multimediaQuestion = interview.GetMultimediaQuestion(entityIdentity);
            if (multimediaQuestion.IsAnswered())
            {
                var multimediaAnswer = multimediaQuestion.GetAnswer();
                this.Answer =  this.imageFileStorage.GetInterviewBinaryData(this.interviewId, multimediaAnswer.FileName);
                this.AnswerFileName = multimediaAnswer.FileName;
            }

            this.eventRegistry.Subscribe(this, interviewId);
        }

        private async Task RequestAnswerAsync()
        {
            if (this.IsSignature)
            {
                if (this.Answer?.Length > 0)
                {
                    var pictureFileName = this.GetPictureFileName();
                    var oldFileName = this.AnswerFileName;
                    var oldAnswerTimeUtc = this.GetCurrentAnswerTimeUtc();
                    var oldFileData = !string.IsNullOrEmpty(oldFileName) &&
                                      oldFileName == pictureFileName
                        ? await this.imageFileStorage.GetInterviewBinaryDataAsync(this.interviewId, oldFileName)
                        : null;

                    this.StorePictureFile(new MemoryStream(this.Answer), pictureFileName);

                    var command = new AnswerPictureQuestionCommand(
                        this.interviewId,
                        this.userId,
                        this.questionIdentity.Id,
                        this.questionIdentity.RosterVector,
                        pictureFileName);

                    try
                    {
                        if (!await this.Answering.SendQuestionCommandAndGetResultAsync(command))
                        {
                            await this.RestorePictureAfterFailedAnswerAsync(
                                pictureFileName, oldFileName, oldAnswerTimeUtc, oldFileData);
                            return;
                        }
                        await this.ApplyCommittedPictureAnswerAsync(oldFileName, pictureFileName);
                    }
                    catch (Exception ex)
                    {
                        if (await this.TryHandleCommittedPictureAnswerAsync(command, oldFileName, pictureFileName))
                            return;

                        await this.RestorePictureAfterFailedAnswerAsync(
                            pictureFileName, oldFileName, oldAnswerTimeUtc, oldFileData);
                        if (ex is InterviewException interviewException)
                        {
                            await this.QuestionState.Validity.ProcessException(interviewException);
                            return;
                        }

                        throw;
                    }
                }
            }
            else
            {
                var choosen = await this.userInteractionService.SelectOneOptionFromList(
                    UIResources.Multimedia_PictureSource, new[]
                    {
                        UIResources.Multimedia_TakePhoto,
                        UIResources.Multimedia_PickFromGallery
                    });

                try
                {
                    string pictureFileName = null;
                    Stream pictureStream = null;
                    if (choosen == UIResources.Multimedia_TakePhoto)
                    {
                        pictureStream = await this.pictureChooser.TakePicture();
                        if (pictureStream != null)
                            pictureFileName = this.GetPictureFileName();
                    }
                    else if (choosen == UIResources.Multimedia_PickFromGallery)
                    {
                        var choosePictureResult = await this.pictureChooser.ChoosePictureGallery();
                        if (choosePictureResult != null)
                        {
                            var extension = fileSystemAccessor.GetFileExtension(choosePictureResult.FileName);
                            pictureFileName = this.GetPictureFileName(extension);
                            pictureStream = choosePictureResult.Stream;
                        }
                    }

                    if (pictureStream != null)
                    {
                        using (pictureStream)
                        {
                            var oldFileName = this.AnswerFileName;
                            var oldAnswerTimeUtc = this.GetCurrentAnswerTimeUtc();
                            var oldFileData = !string.IsNullOrEmpty(oldFileName) &&
                                              oldFileName == pictureFileName
                                ? await this.imageFileStorage.GetInterviewBinaryDataAsync(this.interviewId, oldFileName)
                                : null;

                            this.StorePictureFile(pictureStream, pictureFileName);

                            var command = new AnswerPictureQuestionCommand(
                                this.interviewId,
                                this.userId,
                                this.questionIdentity.Id,
                                this.questionIdentity.RosterVector,
                                pictureFileName);

                            try
                            {
                                if (!await this.Answering.SendQuestionCommandAndGetResultAsync(command))
                                {
                                    await this.RestorePictureAfterFailedAnswerAsync(
                                        pictureFileName, oldFileName, oldAnswerTimeUtc, oldFileData);
                                    return;
                                }
                                await this.ApplyCommittedPictureAnswerAsync(oldFileName, pictureFileName,
                                    async () => this.Answer =
                                        await this.imageFileStorage.GetInterviewBinaryDataAsync(this.interviewId,
                                            pictureFileName));
                            }
                            catch (Exception ex)
                            {
                                if (await this.TryHandleCommittedPictureAnswerAsync(command, oldFileName, pictureFileName,
                                        async () => this.Answer =
                                            await this.imageFileStorage.GetInterviewBinaryDataAsync(this.interviewId,
                                                pictureFileName)))
                                    return;

                                await this.RestorePictureAfterFailedAnswerAsync(
                                    pictureFileName, oldFileName, oldAnswerTimeUtc, oldFileData);
                                if (ex is InterviewException interviewException)
                                {
                                    await this.QuestionState.Validity.ProcessException(interviewException);
                                    return;
                                }

                                throw;
                            }
                        }
                    }
                }
                catch (PictureProcessingException ppe)
                {
                    await this.QuestionState.Validity.MarkAnswerAsNotSavedWithMessage(ppe.Message);
                }
                catch (MissingPermissionsException e) when (e.PermissionType == typeof(Permissions.Camera))
                {
                    if (this.Answer != null)
                        this.userInteractionService.ShowToast(UIResources.MissingPermissions_Camera);
                    else
                        await this.QuestionState.Validity.MarkAnswerAsNotSavedWithMessage(UIResources
                            .MissingPermissions_Camera);
                }
                catch (MissingPermissionsException e) when (e.PermissionType == typeof(Permissions.StorageWrite))
                {
                    if (this.Answer != null)
                        this.userInteractionService.ShowToast(UIResources.MissingPermissions_Storage);
                    else
                        await this.QuestionState.Validity.MarkAnswerAsNotSavedWithMessage(UIResources
                            .MissingPermissions_Storage);
                }
                catch (MissingPermissionsException mpe)
                {
                    if (this.Answer != null)
                        this.userInteractionService.ShowToast(mpe.Message);
                    else
                        await this.QuestionState.Validity.MarkAnswerAsNotSavedWithMessage(mpe.Message);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        private async Task RemoveAnswerAsync()
        {
            try
            {
                await this.imageFileStorage.RemoveInterviewBinaryData(this.interviewId, this.AnswerFileName);

                await this.Answering.SendQuestionCommandAsync(
                    new RemoveAnswerCommand(this.interviewId,
                        this.userId,
                        this.questionIdentity));
                await this.QuestionState.Validity.ExecutedWithoutExceptions();
            }
            catch (InterviewException exception)
            {
                await this.QuestionState.Validity.ProcessException(exception);
            }
        }

        public void Handle(AnswersRemoved @event)
        {
            foreach (var question in @event.Questions)
            {
                if (this.questionIdentity.Equals(question.Id, question.RosterVector))
                {
                    this.imageFileStorage.RemoveInterviewBinaryData(this.interviewId, this.AnswerFileName);
                    this.Answer = null;
                    this.AnswerFileName = null;
                }
            }
        }

        private async Task RestorePictureAfterFailedAnswerAsync(
            string pictureFileName, string oldFileName, DateTime? oldAnswerTimeUtc, byte[] oldFileData)
        {
            var currentAnswer = this.interviewRepository.Get(this.interviewId.ToString("N"))
                ?.GetMultimediaQuestion(this.questionIdentity)
                ?.GetAnswer();

            if (!string.Equals(currentAnswer?.FileName, oldFileName, StringComparison.Ordinal)
                || currentAnswer?.AnswerTimeUtc != oldAnswerTimeUtc)
            {
                if (!string.Equals(currentAnswer?.FileName, pictureFileName, StringComparison.Ordinal))
                    await this.imageFileStorage.RemoveInterviewBinaryData(this.interviewId, pictureFileName);

                this.Answer = currentAnswer == null
                    ? null
                    : await this.imageFileStorage.GetInterviewBinaryDataAsync(this.interviewId, currentAnswer.FileName);
                this.AnswerFileName = currentAnswer?.FileName;
                return;
            }

            if (oldFileName == pictureFileName && oldFileData != null)
            {
                await this.imageFileStorage.RemoveInterviewBinaryData(this.interviewId, pictureFileName);
                this.imageFileStorage.StoreInterviewBinaryData(this.interviewId, oldFileName, oldFileData, null);
            }
            else
            {
                await this.imageFileStorage.RemoveInterviewBinaryData(this.interviewId, pictureFileName);
            }

            if (!string.IsNullOrEmpty(oldFileName))
            {
                this.Answer = await this.imageFileStorage.GetInterviewBinaryDataAsync(this.interviewId, oldFileName);
                this.AnswerFileName = oldFileName;
            }
            else
            {
                this.Answer = null;
                this.AnswerFileName = null;
            }
        }

        private DateTime? GetCurrentAnswerTimeUtc() =>
            this.interviewRepository.Get(this.interviewId.ToString("N"))
                ?.GetMultimediaQuestion(this.questionIdentity)
                ?.GetAnswer()
                ?.AnswerTimeUtc;

        private async Task RemoveOldPictureAsync(string oldFileName, string pictureFileName)
        {
            if (string.IsNullOrEmpty(oldFileName) || oldFileName == pictureFileName)
                return;

            try
            {
                await this.imageFileStorage.RemoveInterviewBinaryData(this.interviewId, oldFileName);
            }
            catch (Exception exception)
            {
                this.logger.Error($"Failed to remove old picture {oldFileName} for interview {this.interviewId}.", exception);
            }
        }

        private async Task<bool> TryHandleCommittedPictureAnswerAsync(
            AnswerPictureQuestionCommand command,
            string oldFileName,
            string pictureFileName,
            Func<Task> onAnswerCommitted = null)
        {
            var savedAnswer = this.interviewRepository.Get(this.interviewId.ToString("N"))
                ?.GetMultimediaQuestion(this.questionIdentity)
                ?.GetAnswer();

            if (savedAnswer == null
                || !string.Equals(savedAnswer.FileName, pictureFileName, StringComparison.Ordinal)
                || savedAnswer.AnswerTimeUtc != command.OriginDate.UtcDateTime)
                return false;

            await this.ApplyCommittedPictureAnswerAsync(oldFileName, pictureFileName, onAnswerCommitted);
            return true;
        }

        private async Task ApplyCommittedPictureAnswerAsync(
            string oldFileName,
            string pictureFileName,
            Func<Task> onAnswerCommitted = null)
        {
            if (onAnswerCommitted != null)
                await onAnswerCommitted();

            this.AnswerFileName = pictureFileName;
            await this.QuestionState.Validity.ExecutedWithoutExceptions();
            await this.RemoveOldPictureAsync(oldFileName, pictureFileName);
        }

        private void StorePictureFile(Stream pictureStream, string pictureFileName)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                pictureStream.CopyTo(ms);
                byte[] pictureBytes = ms.ToArray();
                this.imageFileStorage.StoreInterviewBinaryData(this.interviewId, pictureFileName, pictureBytes, null);
            }
        }

        private string GetSignaturePointsFileName() => $"{this.variableName}__{this.questionIdentity.RosterVector}__signature.json";
        private string GetPictureFileName(string extension = ".jpg") => AnswerUtils.GetPictureFileName(this.variableName, this.questionIdentity.RosterVector, extension);

        public void Dispose()
        {
            this.eventRegistry.Unsubscribe(this);
            this.QuestionState.Dispose();
            this.InstructionViewModel.Dispose();
        }
    }
}
