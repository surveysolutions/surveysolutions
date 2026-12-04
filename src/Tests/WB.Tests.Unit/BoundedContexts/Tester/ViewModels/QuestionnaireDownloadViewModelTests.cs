using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using MvvmCross.Tests;
using NUnit.Framework;
using WB.Core.BoundedContexts.Tester.Services;
using WB.Core.BoundedContexts.Tester.ViewModels;
using WB.Core.GenericSubdomains.Portable.Implementation;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.Enumerator.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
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
    }
}
