using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Moq;
using MvvmCross.Base;
using MvvmCross.Plugin.Messenger;
using MvvmCross.Tests;
using MvvmCross.Views;
using NUnit.Framework;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.Infrastructure.FileSystem;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Commands.Interview.Base;
using WB.Core.SharedKernels.DataCollection.Events.Interview;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.Enumerator.Implementation.Services;
using WB.Core.SharedKernels.Enumerator.Properties;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure;
using WB.Core.SharedKernels.Enumerator.Utils;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails.Questions;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails.Questions.State;
using WB.Tests.Abc;
using Xamarin.Essentials;

namespace WB.Tests.Unit.SharedKernels.Enumerator.ViewModels
{
    [TestOf(typeof(MultimediaQuestionViewModel))]
    internal class MultimediaQuestionViewModelTests : MvxIoCSupportingTest
    {
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            base.Setup();

            var dispatcher = Create.Fake.MvxMainThreadDispatcher1();
            Ioc.RegisterSingleton<IMvxViewDispatcher>(dispatcher);
            Ioc.RegisterSingleton<IMvxMainThreadAsyncDispatcher>(dispatcher);
            Ioc.RegisterType<ThrottlingViewModel>(() => Create.ViewModel.ThrottlingViewModel());
            Ioc.RegisterSingleton<IMvxMessenger>(Mock.Of<IMvxMessenger>());
        }

        [Test]
        public async Task when_photo_capture_is_cancelled_should_return_to_picture_question()
        {
            var pictureChooser = new Mock<IPictureChooser>();
            pictureChooser.Setup(x => x.TakePicture()).ThrowsAsync(new TaskCanceledException());
            var userInteractionService = new Mock<IUserInteractionService>();
            userInteractionService
                .Setup(x => x.SelectOneOptionFromList(It.IsAny<string>(), It.IsAny<string[]>()))
                .ReturnsAsync(WB.Core.SharedKernels.Enumerator.Properties.UIResources.Multimedia_TakePhoto);

            var viewModel = new MultimediaQuestionViewModel(
                Create.Service.Principal(Guid.NewGuid()),
                Mock.Of<IStatefulInterviewRepository>(),
                Mock.Of<IImageFileStorage>(),
                Create.Service.LiteEventRegistry(),
                Mock.Of<IQuestionnaireStorage>(),
                pictureChooser.Object,
                userInteractionService.Object,
                Mock.Of<IViewModelNavigationService>(),
                Create.ViewModel.QuestionState<PictureQuestionAnswered>(),
                Create.ViewModel.QuestionInstructionViewModel(),
                new AnsweringViewModel(Mock.Of<ICommandService>(), Mock.Of<IUserInterfaceStateService>(), Mock.Of<ILogger>()),
                Mock.Of<IFileSystemAccessor>(),
                Mock.Of<ILogger>());

            await viewModel.RequestAnswerCommand.ExecuteAsync();

            pictureChooser.Verify(x => x.TakePicture(), Times.Once);
        }

        private static IEnumerable<TestCaseData> MissingPermissionCases()
        {
            yield return new TestCaseData(
                    new MissingPermissionsException("no camera", typeof(Permissions.Camera)),
                    UIResources.MissingPermissions_Camera)
                .SetName("when_camera_permission_denied");

            yield return new TestCaseData(
                    new MissingPermissionsException("no storage", typeof(Permissions.StorageWrite)),
                    UIResources.MissingPermissions_Storage)
                .SetName("when_storage_permission_denied");

            yield return new TestCaseData(
                    new MissingPermissionsException("custom permission error", new Exception("inner")),
                    "custom permission error")
                .SetName("when_generic_permission_error_occurs");
        }

        private static MultimediaQuestionViewModel CreateViewModel(
            IPrincipal principal = null,
            IStatefulInterviewRepository interviewRepository = null,
            IImageFileStorage imageFileStorage = null,
            IViewModelEventRegistry eventRegistry = null,
            IQuestionnaireStorage questionnaireStorage = null,
            IPictureChooser pictureChooser = null,
            IUserInteractionService userInteractionService = null,
            IViewModelNavigationService viewModelNavigationService = null,
            QuestionStateViewModel<PictureQuestionAnswered> questionStateViewModel = null,
            QuestionInstructionViewModel instructionViewModel = null,
            AnsweringViewModel answering = null,
            IFileSystemAccessor fileSystemAccessor = null)
        {
            return new MultimediaQuestionViewModel(
                principal: principal ?? Mock.Of<IPrincipal>(p => p.CurrentUserIdentity == Mock.Of<IUserIdentity>(u => u.UserId == Guid.NewGuid())),
                interviewRepository: interviewRepository ?? Mock.Of<IStatefulInterviewRepository>(),
                imageFileStorage: imageFileStorage ?? Mock.Of<IImageFileStorage>(),
                eventRegistry: eventRegistry ?? Mock.Of<IViewModelEventRegistry>(),
                questionnaireStorage: questionnaireStorage ?? Mock.Of<IQuestionnaireStorage>(),
                pictureChooser: pictureChooser ?? Mock.Of<IPictureChooser>(),
                userInteractionService: userInteractionService ?? Mock.Of<IUserInteractionService>(),
                viewModelNavigationService: viewModelNavigationService ?? Mock.Of<IViewModelNavigationService>(),
                questionStateViewModel: questionStateViewModel ?? Mock.Of<QuestionStateViewModel<PictureQuestionAnswered>>(),
                instructionViewModel: instructionViewModel ?? Mock.Of<QuestionInstructionViewModel>(),
                answering: answering ?? Mock.Of<AnsweringViewModel>(),
                fileSystemAccessor: fileSystemAccessor ?? Mock.Of<IFileSystemAccessor>(),
                logger: Mock.Of<ILogger>());
        }

        private static void SetPrivateFields(MultimediaQuestionViewModel viewModel,
            Identity questionIdentity = null,
            string variableName = "q1")
        {
            var type = typeof(MultimediaQuestionViewModel);
            type.GetField("questionIdentity", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(viewModel, questionIdentity ?? Create.Entity.Identity());
            type.GetField("variableName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(viewModel, variableName);
        }

        private static MultimediaQuestionViewModel CreateViewModelForPermissionsFailure(
            MissingPermissionsException exception,
            Mock<IUserInteractionService> userInteractionService,
            Mock<ValidityViewModel> validityViewModel)
        {
            var pictureChooser = new Mock<IPictureChooser>();
            pictureChooser.Setup(p => p.TakePicture()).ThrowsAsync(exception);

            userInteractionService
                .Setup(u => u.SelectOneOptionFromList(It.IsAny<string>(), It.IsAny<string[]>()))
                .ReturnsAsync(UIResources.Multimedia_TakePhoto);

            var questionState = new Mock<QuestionStateViewModel<PictureQuestionAnswered>>();
            questionState.Setup(q => q.Validity).Returns(validityViewModel.Object);

            var viewModel = CreateViewModel(
                pictureChooser: pictureChooser.Object,
                userInteractionService: userInteractionService.Object,
                questionStateViewModel: questionState.Object);

            SetPrivateFields(viewModel);
            return viewModel;
        }

        [TestCaseSource(nameof(MissingPermissionCases))]
        public async Task when_permission_request_fails_for_answered_question_should_show_toast(
            MissingPermissionsException exception,
            string expectedMessage)
        {
            var userInteractionService = new Mock<IUserInteractionService>();
            var validityViewModel = new Mock<ValidityViewModel>();
            var viewModel = CreateViewModelForPermissionsFailure(exception, userInteractionService, validityViewModel);
            viewModel.Answer = new byte[] { 1, 2, 3 };

            await viewModel.RequestAnswerCommand.ExecuteAsync();

            userInteractionService.Verify(
                u => u.ShowToast(expectedMessage, It.IsAny<bool>(), It.IsAny<bool>()),
                Times.Once,
                "ShowToast should be called when retake fails but answer already exists");
            validityViewModel.Verify(
                v => v.MarkAnswerAsNotSavedWithMessage(It.IsAny<string>()),
                Times.Never,
                "MarkAnswerAsNotSavedWithMessage should not be called when question already has an answer");
        }

        [TestCaseSource(nameof(MissingPermissionCases))]
        public async Task when_permission_request_fails_for_unanswered_question_should_mark_answer_as_not_saved(
            MissingPermissionsException exception,
            string expectedMessage)
        {
            var userInteractionService = new Mock<IUserInteractionService>();
            var validityViewModel = new Mock<ValidityViewModel>();
            var viewModel = CreateViewModelForPermissionsFailure(exception, userInteractionService, validityViewModel);

            await viewModel.RequestAnswerCommand.ExecuteAsync();

            validityViewModel.Verify(
                v => v.MarkAnswerAsNotSavedWithMessage(expectedMessage),
                Times.Once,
                "MarkAnswerAsNotSavedWithMessage should be called when there is no existing answer");
            userInteractionService.Verify(
                u => u.ShowToast(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()),
                Times.Never,
                "ShowToast should not be called when there is no existing answer");
        }

        [Test]
        public async Task when_picking_picture_from_gallery_and_post_commit_exception_occurs_should_keep_committed_answer_and_cleanup_old_file()
        {
            var interviewId = Guid.NewGuid();
            var questionIdentity = Create.Entity.Identity();
            const string variableName = "photo";
            const string oldFileName = "photo__.jpg";
            const string newFileName = "photo__.png";
            var oldPicture = new byte[] { 9, 8, 7 };
            var newPicture = new byte[] { 1, 2, 3 };
            DateTime? committedAnswerTimeUtc = null;

            var questionnaireIdentity = Create.Entity.QuestionnaireIdentity();
            var beforeUploadInterview = new Mock<IStatefulInterview>();
            beforeUploadInterview.SetupGet(x => x.Id).Returns(interviewId);
            beforeUploadInterview.Setup(x => x.QuestionnaireIdentity).Returns(questionnaireIdentity);
            beforeUploadInterview.Setup(x => x.GetMultimediaQuestion(questionIdentity))
                .Returns(new InterviewTreeMultimediaQuestion(oldFileName, DateTime.UtcNow.AddMinutes(-1)));

            var afterCommitInterview = new Mock<IStatefulInterview>();
            afterCommitInterview.SetupGet(x => x.Id).Returns(interviewId);
            afterCommitInterview.Setup(x => x.GetMultimediaQuestion(questionIdentity))
                .Returns(() => new InterviewTreeMultimediaQuestion(newFileName, committedAnswerTimeUtc));

            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.SetupSequence(x => x.Get(It.IsAny<string>()))
                .Returns(beforeUploadInterview.Object)
                .Returns(beforeUploadInterview.Object)
                .Returns(afterCommitInterview.Object);

            var questionnaire = Mock.Of<IQuestionnaire>(x => x.GetQuestionVariableName(questionIdentity.Id) == variableName);
            var questionnaireStorage = new Mock<IQuestionnaireStorage>();
            questionnaireStorage.Setup(x => x.GetQuestionnaire(questionnaireIdentity, null)).Returns(questionnaire);

            var imageFileStorage = new Mock<IImageFileStorage>();
            imageFileStorage.Setup(x => x.GetInterviewBinaryData(interviewId, oldFileName)).Returns(oldPicture);
            imageFileStorage.Setup(x => x.GetInterviewBinaryDataAsync(interviewId, newFileName)).ReturnsAsync(newPicture);

            var pictureChooser = new Mock<IPictureChooser>();
            pictureChooser.Setup(x => x.ChoosePictureGallery())
                .ReturnsAsync(new ChoosePictureResult("newphoto.png", new MemoryStream(newPicture)));

            var userInteractionService = new Mock<IUserInteractionService>();
            userInteractionService.Setup(x => x.SelectOneOptionFromList(UIResources.Multimedia_PictureSource, It.IsAny<string[]>()))
                .ReturnsAsync(UIResources.Multimedia_PickFromGallery);

            var answering = new Mock<AnsweringViewModel>();
            answering.Setup(x => x.SendQuestionCommandAndGetResultAsync(It.IsAny<QuestionCommand>()))
                .Callback<QuestionCommand>(command => committedAnswerTimeUtc = command.OriginDate.UtcDateTime)
                .ThrowsAsync(new InvalidOperationException("boom"));

            var questionStateViewModel = new Mock<QuestionStateViewModel<PictureQuestionAnswered>>();
            var validityViewModel = new Mock<ValidityViewModel>();
            questionStateViewModel.Setup(x => x.Validity).Returns(validityViewModel.Object);

            var fileSystemAccessor = new Mock<IFileSystemAccessor>();
            fileSystemAccessor.Setup(x => x.GetFileExtension("newphoto.png")).Returns(".png");

            var viewModel = CreateViewModel(
                interviewRepository: interviewRepository.Object,
                imageFileStorage: imageFileStorage.Object,
                questionnaireStorage: questionnaireStorage.Object,
                pictureChooser: pictureChooser.Object,
                userInteractionService: userInteractionService.Object,
                questionStateViewModel: questionStateViewModel.Object,
                answering: answering.Object,
                fileSystemAccessor: fileSystemAccessor.Object);

            viewModel.Init(interviewId.ToString("N"), questionIdentity, Create.Other.NavigationState());

            await viewModel.RequestAnswerCommand.ExecuteAsync();

            Assert.That(viewModel.Answer, Is.EqualTo(newPicture));
            Assert.That(viewModel.AnswerFileName, Is.EqualTo(newFileName));
            validityViewModel.Verify(x => x.ExecutedWithoutExceptions(), Times.Once);
            validityViewModel.Verify(x => x.ProcessException(It.IsAny<Exception>()), Times.Never);
            imageFileStorage.Verify(x => x.RemoveInterviewBinaryData(interviewId, oldFileName), Times.Once);
            imageFileStorage.Verify(x => x.RemoveInterviewBinaryData(interviewId, newFileName), Times.Never);
        }

        [Test]
        public async Task when_picture_answer_is_removed_during_failed_replacement_should_not_restore_stale_answer()
        {
            var interviewId = Guid.NewGuid();
            var questionIdentity = Create.Entity.Identity();
            const string variableName = "photo";
            const string fileName = "photo__.png";
            var oldPicture = new byte[] { 9, 8, 7 };
            var newPicture = new byte[] { 1, 2, 3 };
            var questionnaireIdentity = Create.Entity.QuestionnaireIdentity();

            var beforeUploadInterview = new Mock<IStatefulInterview>();
            beforeUploadInterview.SetupGet(x => x.Id).Returns(interviewId);
            beforeUploadInterview.Setup(x => x.QuestionnaireIdentity).Returns(questionnaireIdentity);
            beforeUploadInterview.Setup(x => x.GetMultimediaQuestion(questionIdentity))
                .Returns(new InterviewTreeMultimediaQuestion(fileName, DateTime.UtcNow.AddMinutes(-1)));

            var afterRemovalInterview = new Mock<IStatefulInterview>();
            afterRemovalInterview.Setup(x => x.GetMultimediaQuestion(questionIdentity)).Returns((InterviewTreeMultimediaQuestion)null);

            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.SetupSequence(x => x.Get(It.IsAny<string>()))
                .Returns(beforeUploadInterview.Object)
                .Returns(beforeUploadInterview.Object)
                .Returns(afterRemovalInterview.Object);

            var questionnaire = Mock.Of<IQuestionnaire>(x => x.GetQuestionVariableName(questionIdentity.Id) == variableName);
            var questionnaireStorage = new Mock<IQuestionnaireStorage>();
            questionnaireStorage.Setup(x => x.GetQuestionnaire(questionnaireIdentity, null)).Returns(questionnaire);

            var imageFileStorage = new Mock<IImageFileStorage>();
            imageFileStorage.Setup(x => x.GetInterviewBinaryData(interviewId, fileName)).Returns(oldPicture);

            var pictureChooser = new Mock<IPictureChooser>();
            pictureChooser.Setup(x => x.ChoosePictureGallery())
                .ReturnsAsync(new ChoosePictureResult("newphoto.png", new MemoryStream(newPicture)));

            var userInteractionService = new Mock<IUserInteractionService>();
            userInteractionService.Setup(x => x.SelectOneOptionFromList(UIResources.Multimedia_PictureSource, It.IsAny<string[]>()))
                .ReturnsAsync(UIResources.Multimedia_PickFromGallery);

            var answering = new Mock<AnsweringViewModel>();
            answering.Setup(x => x.SendQuestionCommandAndGetResultAsync(It.IsAny<QuestionCommand>()))
                .ReturnsAsync(false);

            var fileSystemAccessor = new Mock<IFileSystemAccessor>();
            fileSystemAccessor.Setup(x => x.GetFileExtension("newphoto.png")).Returns(".png");

            var viewModel = CreateViewModel(
                interviewRepository: interviewRepository.Object,
                imageFileStorage: imageFileStorage.Object,
                questionnaireStorage: questionnaireStorage.Object,
                pictureChooser: pictureChooser.Object,
                userInteractionService: userInteractionService.Object,
                answering: answering.Object,
                fileSystemAccessor: fileSystemAccessor.Object);

            viewModel.Init(interviewId.ToString("N"), questionIdentity, Create.Other.NavigationState());

            await viewModel.RequestAnswerCommand.ExecuteAsync();

            Assert.That(viewModel.Answer, Is.Null);
            Assert.That(viewModel.AnswerFileName, Is.Null);
            imageFileStorage.Verify(x => x.StoreInterviewBinaryData(
                interviewId, fileName, oldPicture, It.IsAny<string>()), Times.Never);
            imageFileStorage.Verify(x => x.RemoveInterviewBinaryData(interviewId, fileName), Times.Once);
        }

        [Test]
        public async Task when_same_picture_is_committed_during_failed_replacement_should_not_restore_stale_file()
        {
            var interviewId = Guid.NewGuid();
            var questionIdentity = Create.Entity.Identity();
            const string variableName = "photo";
            const string fileName = "photo__.png";
            var oldAnswerTimeUtc = DateTime.UtcNow.AddMinutes(-2);
            var newAnswerTimeUtc = DateTime.UtcNow.AddMinutes(-1);
            var oldPicture = new byte[] { 9, 8, 7 };
            var newPicture = new byte[] { 1, 2, 3 };
            var questionnaireIdentity = Create.Entity.QuestionnaireIdentity();

            var beforeUploadInterview = new Mock<IStatefulInterview>();
            beforeUploadInterview.SetupGet(x => x.Id).Returns(interviewId);
            beforeUploadInterview.Setup(x => x.QuestionnaireIdentity).Returns(questionnaireIdentity);
            beforeUploadInterview.Setup(x => x.GetMultimediaQuestion(questionIdentity))
                .Returns(new InterviewTreeMultimediaQuestion(fileName, oldAnswerTimeUtc));

            var afterReplacementInterview = new Mock<IStatefulInterview>();
            afterReplacementInterview.Setup(x => x.GetMultimediaQuestion(questionIdentity))
                .Returns(new InterviewTreeMultimediaQuestion(fileName, newAnswerTimeUtc));

            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.SetupSequence(x => x.Get(It.IsAny<string>()))
                .Returns(beforeUploadInterview.Object)
                .Returns(beforeUploadInterview.Object)
                .Returns(afterReplacementInterview.Object);

            var questionnaire = Mock.Of<IQuestionnaire>(x => x.GetQuestionVariableName(questionIdentity.Id) == variableName);
            var questionnaireStorage = new Mock<IQuestionnaireStorage>();
            questionnaireStorage.Setup(x => x.GetQuestionnaire(questionnaireIdentity, null)).Returns(questionnaire);

            var imageFileStorage = new Mock<IImageFileStorage>();
            imageFileStorage.Setup(x => x.GetInterviewBinaryData(interviewId, fileName)).Returns(oldPicture);
            imageFileStorage.SetupSequence(x => x.GetInterviewBinaryDataAsync(interviewId, fileName))
                .ReturnsAsync(oldPicture)
                .ReturnsAsync(newPicture);

            var pictureChooser = new Mock<IPictureChooser>();
            pictureChooser.Setup(x => x.ChoosePictureGallery())
                .ReturnsAsync(new ChoosePictureResult("newphoto.png", new MemoryStream(newPicture)));

            var userInteractionService = new Mock<IUserInteractionService>();
            userInteractionService.Setup(x => x.SelectOneOptionFromList(UIResources.Multimedia_PictureSource, It.IsAny<string[]>()))
                .ReturnsAsync(UIResources.Multimedia_PickFromGallery);

            var answering = new Mock<AnsweringViewModel>();
            answering.Setup(x => x.SendQuestionCommandAndGetResultAsync(It.IsAny<QuestionCommand>()))
                .ReturnsAsync(false);

            var fileSystemAccessor = new Mock<IFileSystemAccessor>();
            fileSystemAccessor.Setup(x => x.GetFileExtension("newphoto.png")).Returns(".png");

            var viewModel = CreateViewModel(
                interviewRepository: interviewRepository.Object,
                imageFileStorage: imageFileStorage.Object,
                questionnaireStorage: questionnaireStorage.Object,
                pictureChooser: pictureChooser.Object,
                userInteractionService: userInteractionService.Object,
                answering: answering.Object,
                fileSystemAccessor: fileSystemAccessor.Object);

            viewModel.Init(interviewId.ToString("N"), questionIdentity, Create.Other.NavigationState());

            await viewModel.RequestAnswerCommand.ExecuteAsync();

            Assert.That(viewModel.Answer, Is.EqualTo(newPicture));
            Assert.That(viewModel.AnswerFileName, Is.EqualTo(fileName));
            imageFileStorage.Verify(x => x.RemoveInterviewBinaryData(interviewId, fileName), Times.Never);
            imageFileStorage.Verify(x => x.StoreInterviewBinaryData(
                interviewId, fileName, oldPicture, It.IsAny<string>()), Times.Never);
        }
    }
}
