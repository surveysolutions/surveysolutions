using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Main.Core.Documents;
using Moq;
using MvvmCross.Tests;
using NUnit.Framework;
using WB.Core.BoundedContexts.Tester.Implementation.Services;
using WB.Core.BoundedContexts.Tester.Services;
using WB.Core.BoundedContexts.Tester.ViewModels;
using WB.Core.GenericSubdomains.Portable.Implementation;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Commands.Interview.Base;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Implementation.Accessors;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities.Answers;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Core.SharedKernels.Enumerator.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure.Storage;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure;
using WB.Core.SharedKernels.Enumerator.Utils;
using WB.Core.SharedKernels.Enumerator.ViewModels;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails;
using WB.Core.SharedKernels.Enumerator.Views;
using WB.Core.SharedKernels.Questionnaire.Translations;
using WB.Core.SharedKernels.SurveySolutions.Api.Designer;
using WB.Core.SharedKernels.SurveySolutions.ReusableCategories;
using WB.Tests.Abc;

namespace WB.Tests.Unit.BoundedContexts.Tester.ViewModels
{
    [TestFixture]
    [TestOf(typeof(QuestionnaireDownloadViewModel))]
    public class QuestionnaireDownloadViewModelTests : MvxIoCSupportingTest
    {
        [SetUp]
        public void SetUp() => Setup();

        [Test]
        public async Task when_downloading_same_questionnaire_twice_should_import_it_with_different_identities()
        {
            var questionnaireId = Guid.NewGuid();
            var designerApiService = new Mock<IDesignerApiService>();
            designerApiService
                .Setup(x => x.GetQuestionnaireAsync(It.IsAny<string>(), It.IsAny<IProgress<TransferProgress>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new Questionnaire(Create.Entity.QuestionnaireDocumentWithOneChapter(), "assembly"));
            designerApiService.Setup(x => x.GetTranslationsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TranslationDto>());
            designerApiService.Setup(x => x.GetReusableCategoriesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReusableCategoriesDto>());

            var importedIdentities = new List<QuestionnaireIdentity>();
            var importService = new Mock<IQuestionnaireImportService>();
            importService
                .Setup(x => x.ImportQuestionnaire(It.IsAny<QuestionnaireIdentity>(), It.IsAny<Main.Core.Documents.QuestionnaireDocument>(),
                    It.IsAny<string>(), It.IsAny<TranslationDto[]>(), It.IsAny<ReusableCategoriesDto[]>()))
                .Callback<QuestionnaireIdentity, Main.Core.Documents.QuestionnaireDocument, string, TranslationDto[], ReusableCategoriesDto[]>(
                    (identity, _, _, _, _) => importedIdentities.Add(identity));

            var viewModel = new QuestionnaireDownloadViewModel(Mock.Of<ITesterPrincipal>(), designerApiService.Object,
                Mock.Of<ICommandService>(), importService.Object, Mock.Of<IViewModelNavigationService>(),
                Mock.Of<IFriendlyErrorMessageService>(), Mock.Of<IUserInteractionService>(), Mock.Of<ILogger>(),
                Mock.Of<IExecutedCommandsStorage>(), Mock.Of<IAttachmentContentStorage>(), Mock.Of<IQuestionnaireStorage>());

            var first = await viewModel.DownloadQuestionnaireWithAllDependenciesAsync(questionnaireId.ToString(), "title",
                new Progress<string>(), CancellationToken.None);
            var second = await viewModel.DownloadQuestionnaireWithAllDependenciesAsync(questionnaireId.ToString(), "title",
                new Progress<string>(), CancellationToken.None);

            first.QuestionnaireId.Should().Be(questionnaireId);
            second.QuestionnaireId.Should().Be(questionnaireId);
            second.Should().NotBe(first);
            importedIdentities.Should().Equal(first, second);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task when_reload_navigation_is_denied_and_retried_should_preserve_active_resources_and_commands(bool replayFails)
        {
            var questionnaireId = Guid.NewGuid();
            var original = new QuestionnaireIdentity(questionnaireId, -1);
            var interviewId = Guid.NewGuid();
            var create = new CreateInterview(interviewId, Guid.NewGuid(), original, new List<InterviewAnswer>(),
                new List<string>(), Guid.NewGuid(), Guid.NewGuid(), null, null, false, InterviewMode.CAPI);
            var commands = new Mock<IExecutedCommandsStorage>();
            commands.Setup(x => x.Get(interviewId)).Returns(new List<InterviewCommand> { create });
            var designer = new Mock<IDesignerApiService>();
            designer.Setup(x => x.GetQuestionnaireAsync(It.IsAny<string>(), It.IsAny<IProgress<TransferProgress>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new Questionnaire(Create.Entity.QuestionnaireDocumentWithOneChapter(), "assembly"));
            designer.Setup(x => x.GetTranslationsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TranslationDto>());
            designer.Setup(x => x.GetReusableCategoriesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReusableCategoriesDto>());
            var navigation = new Mock<IViewModelNavigationService>();
            if (replayFails)
            {
                navigation.Setup(x => x.NavigateToPrefilledQuestionsAsync(It.IsAny<string>())).ReturnsAsync(false);
                navigation.Setup(x => x.NavigateToInterviewAsync(It.IsAny<string>(), It.IsAny<NavigationIdentity>())).ReturnsAsync(true);
            }
            else
                navigation.SetupSequence(x => x.NavigateToInterviewAsync(It.IsAny<string>(), It.IsAny<NavigationIdentity>()))
                    .ReturnsAsync(false).ReturnsAsync(true);
            var commandService = new Mock<ICommandService>();
            if (replayFails)
                commandService.SetupSequence(x => x.ExecuteAsync(It.IsAny<ICommand>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new InvalidOperationException()).Returns(Task.CompletedTask).Returns(Task.CompletedTask);
            var principal = new Mock<ITesterPrincipal>();
            var user = new Mock<IUserIdentity>();
            user.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
            principal.SetupGet(x => x.CurrentUserIdentity).Returns(user.Object);
            var questionnaires = new Mock<IQuestionnaireStorage>();
            var assemblies = new Mock<IQuestionnaireAssemblyAccessor>();
            var translations = Create.Storage.InMemorySqlitePlainStorage<TranslationInstance>();
            var import = new QuestionnaireImportService(questionnaires.Object, assemblies.Object, Mock.Of<IOptionsRepository>(),
                translations, Mock.Of<IPlainKeyValueStorage<QuestionnaireDocument>>());
            import.ImportQuestionnaire(original, Create.Entity.QuestionnaireDocumentWithOneChapter(), "assembly",
                Array.Empty<TranslationDto>(), Array.Empty<ReusableCategoriesDto>());
            import.RetainQuestionnaire(original);
            var translation = new TranslationInstance { Id = Guid.NewGuid().ToString(), QuestionnaireId = original.ToString() };
            translations.Store(translation);
            var viewModel = new QuestionnaireDownloadViewModel(principal.Object, designer.Object,
                commandService.Object, import, navigation.Object, Mock.Of<IFriendlyErrorMessageService>(),
                Mock.Of<IUserInteractionService>(), Mock.Of<ILogger>(), commands.Object,
                Mock.Of<IAttachmentContentStorage>(), questionnaires.Object);

            var firstResult = await viewModel.ReloadQuestionnaireAsync(questionnaireId.ToString(), "title", interviewId,
                new NavigationIdentity(), new Progress<string>(), CancellationToken.None);

            firstResult.Should().BeFalse();
            create.InterviewId.Should().Be(interviewId);
            create.QuestionnaireId.Should().Be(original);
            commands.Verify(x => x.Clear(interviewId), Times.Never);
            var secondResult = await viewModel.ReloadQuestionnaireAsync(questionnaireId.ToString(), "title", interviewId,
                new NavigationIdentity(), new Progress<string>(), CancellationToken.None);

            secondResult.Should().BeTrue();
            questionnaires.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, original.Version), Times.Never);
            assemblies.Verify(x => x.RemoveAssembly(questionnaireId, original.Version), Times.Never);
            translations.GetById(translation.Id).Should().NotBeNull();
            commands.Verify(x => x.Clear(interviewId), Times.Once);
            import.ReleaseQuestionnaire(original);
            questionnaires.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, original.Version), Times.Once);
        }

        [Test]
        public void when_prefilled_screen_is_prepared_and_disposed_should_retain_and_release_its_questionnaire()
        {
            var identity = new QuestionnaireIdentity(Guid.NewGuid(), 1);
            var interviewId = Guid.NewGuid().ToString();
            var interview = new Mock<IStatefulInterview>();
            interview.SetupGet(x => x.QuestionnaireIdentity).Returns(identity);
            var repository = new Mock<IStatefulInterviewRepository>();
            repository.Setup(x => x.Get(interviewId)).Returns(interview.Object);
            var import = new Mock<IQuestionnaireImportService>();
            var downloader = new QuestionnaireDownloadViewModel(Mock.Of<ITesterPrincipal>(), Mock.Of<IDesignerApiService>(),
                Mock.Of<ICommandService>(), import.Object, Mock.Of<IViewModelNavigationService>(),
                Mock.Of<IFriendlyErrorMessageService>(), Mock.Of<IUserInteractionService>(), Mock.Of<ILogger>(),
                Mock.Of<IExecutedCommandsStorage>(), Mock.Of<IAttachmentContentStorage>(), Mock.Of<IQuestionnaireStorage>());
            var screen = new PrefilledQuestionsViewModel(Mock.Of<IInterviewViewModelFactory>(), Mock.Of<IQuestionnaireStorage>(),
                repository.Object, Mock.Of<IViewModelNavigationService>(), Mock.Of<IEnumeratorSettings>(), Mock.Of<ILogger>(),
                Mock.Of<IPrincipal>(), Mock.Of<ICommandService>(), Mock.Of<ICompositeCollectionInflationService>(),
                Create.ViewModel.VibrationViewModel(), downloader);
            screen.PrefilledQuestions = new CompositeCollection<ICompositeEntity>();

            screen.Prepare(new InterviewViewModelArgs { InterviewId = interviewId });
            import.Verify(x => x.RetainQuestionnaire(identity), Times.Once);
            import.Verify(x => x.ReleaseQuestionnaire(identity), Times.Never);
            screen.Dispose();
            import.Verify(x => x.ReleaseQuestionnaire(identity), Times.Once);
        }

        [Test]
        public void when_interview_screen_is_prepared_should_retain_its_questionnaire()
        {
            var identity = new QuestionnaireIdentity(Guid.NewGuid(), 1);
            var interviewId = Guid.NewGuid().ToString();
            var interview = new Mock<IStatefulInterview>();
            interview.SetupGet(x => x.QuestionnaireIdentity).Returns(identity);
            var repository = new Mock<IStatefulInterviewRepository>();
            repository.Setup(x => x.Get(interviewId)).Returns(interview.Object);
            var import = new Mock<IQuestionnaireImportService>();
            var principal = new Mock<ITesterPrincipal>();
            principal.SetupGet(x => x.CurrentUserIdentity).Returns(Mock.Of<IUserIdentity>());
            var downloader = new QuestionnaireDownloadViewModel(principal.Object, Mock.Of<IDesignerApiService>(),
                Mock.Of<ICommandService>(), import.Object, Mock.Of<IViewModelNavigationService>(),
                Mock.Of<IFriendlyErrorMessageService>(), Mock.Of<IUserInteractionService>(), Mock.Of<ILogger>(),
                Mock.Of<IExecutedCommandsStorage>(), Mock.Of<IAttachmentContentStorage>(), Mock.Of<IQuestionnaireStorage>());
            var screen = new TesterInterviewViewModel(principal.Object, Mock.Of<IQuestionnaireStorage>(), repository.Object,
                null, null, Create.Other.NavigationState(), null, Mock.Of<IViewModelNavigationService>(),
                null, null, null, Mock.Of<IInterviewViewModelFactory>(), Mock.Of<ICommandService>(),
                Create.ViewModel.VibrationViewModel(), Mock.Of<IEnumeratorSettings>(), downloader);

            screen.Prepare(new InterviewViewModelArgs { InterviewId = interviewId });

            import.Verify(x => x.RetainQuestionnaire(identity), Times.Once);
        }
    }
}
