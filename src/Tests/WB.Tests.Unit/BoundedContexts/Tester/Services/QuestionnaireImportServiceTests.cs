using System;
using FluentAssertions;
using Main.Core.Documents;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Tester.Implementation.Services;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection.Implementation.Accessors;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure.Storage;
using WB.Core.SharedKernels.Enumerator.Views;
using WB.Core.SharedKernels.SurveySolutions.ReusableCategories;
using WB.Core.SharedKernels.Questionnaire.Translations;
using WB.Tests.Abc;

namespace WB.Tests.Unit.BoundedContexts.Tester.Services
{
    [TestFixture]
    [TestOf(typeof(QuestionnaireImportService))]
    public class QuestionnaireImportServiceTests
    {
        [Test]
        public void when_importing_questionnaire_should_keep_translations_of_other_questionnaire_versions_and_replace_own()
        {
            var questionnaireId = Guid.NewGuid();
            var previous = new QuestionnaireIdentity(questionnaireId, 1);
            var current = new QuestionnaireIdentity(questionnaireId, 2);
            var translations = Create.Storage.InMemorySqlitePlainStorage<TranslationInstance>();
            var previousTranslation = new TranslationInstance { Id = Guid.NewGuid().ToString(), QuestionnaireId = previous.ToString() };
            var staleTranslation = new TranslationInstance { Id = Guid.NewGuid().ToString(), QuestionnaireId = current.ToString() };
            translations.Store(previousTranslation);
            translations.Store(staleTranslation);

            var service = CreateService(translations: translations);

            Import(service, current);

            translations.GetById(previousTranslation.Id).Should().NotBeNull();
            translations.GetById(staleTranslation.Id).Should().BeNull();
        }

        [Test]
        public void when_importing_new_questionnaire_version_should_keep_previous_version_and_remove_older_ones()
        {
            var questionnaireId = Guid.NewGuid();
            var first = new QuestionnaireIdentity(questionnaireId, 1);
            var second = new QuestionnaireIdentity(questionnaireId, 2);
            var third = new QuestionnaireIdentity(questionnaireId, 3);
            var otherQuestionnaire = new QuestionnaireIdentity(Guid.NewGuid(), 4);

            var translations = Create.Storage.InMemorySqlitePlainStorage<TranslationInstance>();
            var questionnaireStorage = new Mock<IQuestionnaireStorage>();
            var options = new Mock<IOptionsRepository>();
            var documents = new Mock<IPlainKeyValueStorage<QuestionnaireDocument>>();
            var assemblies = new Mock<IQuestionnaireAssemblyAccessor>();
            var service = CreateService(questionnaireStorage.Object, assemblies.Object, options.Object, translations, documents.Object);

            Import(service, first);
            Import(service, otherQuestionnaire);
            Import(service, second);
            var firstTranslation = new TranslationInstance { Id = Guid.NewGuid().ToString(), QuestionnaireId = first.ToString() };
            translations.Store(firstTranslation);

            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(It.IsAny<Guid>(), It.IsAny<long>()), Times.Never);

            Import(service, third);

            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, 1), Times.Once);
            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(It.IsAny<Guid>(), It.IsAny<long>()), Times.Once);
            documents.Verify(x => x.Remove(first.ToString()), Times.Once);
            documents.Verify(x => x.Remove(It.IsAny<string>()), Times.Once);
            assemblies.Verify(x => x.RemoveAssembly(questionnaireId, 1), Times.Once);
            options.Verify(x => x.RemoveOptionsForQuestionnaire(first), Times.Exactly(2));
            options.Verify(x => x.RemoveOptionsForQuestionnaire(second), Times.Once);
            translations.GetById(firstTranslation.Id).Should().BeNull();
        }

        [Test]
        public void when_an_older_version_is_retained_should_remove_it_only_after_the_last_screen_releases_it()
        {
            var questionnaireId = Guid.NewGuid();
            var first = new QuestionnaireIdentity(questionnaireId, 1);
            var second = new QuestionnaireIdentity(questionnaireId, 2);
            var third = new QuestionnaireIdentity(questionnaireId, 3);
            var fourth = new QuestionnaireIdentity(questionnaireId, 4);
            var translations = Create.Storage.InMemorySqlitePlainStorage<TranslationInstance>();
            var documents = new Mock<IPlainKeyValueStorage<QuestionnaireDocument>>();
            var questionnaireStorage = new Mock<IQuestionnaireStorage>();
            var assemblies = new Mock<IQuestionnaireAssemblyAccessor>();
            var options = new Mock<IOptionsRepository>();
            var service = CreateService(questionnaireStorage.Object, assemblies.Object, options.Object, translations, documents.Object);

            Import(service, first);
            service.RetainQuestionnaire(first);
            service.RetainQuestionnaire(first);
            var translation = new TranslationInstance { Id = Guid.NewGuid().ToString(), QuestionnaireId = first.ToString() };
            translations.Store(translation);
            Import(service, second);
            Import(service, third);
            Import(service, fourth);

            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, 1), Times.Never);
            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, 2), Times.Once);
            translations.GetById(translation.Id).Should().NotBeNull();
            service.ReleaseQuestionnaire(first);
            assemblies.Verify(x => x.RemoveAssembly(questionnaireId, 1), Times.Never);
            service.ReleaseQuestionnaire(first);

            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, 1), Times.Once);
            documents.Verify(x => x.Remove(first.ToString()), Times.Once);
            assemblies.Verify(x => x.RemoveAssembly(questionnaireId, 1), Times.Once);
            options.Verify(x => x.RemoveOptionsForQuestionnaire(first), Times.Exactly(2));
            translations.GetById(translation.Id).Should().BeNull();
        }

        [Test]
        public void when_assembly_store_fails_should_remove_resources_of_failed_import_and_keep_successful_versions()
        {
            var questionnaireId = Guid.NewGuid();
            var first = new QuestionnaireIdentity(questionnaireId, 1);
            var failed = new QuestionnaireIdentity(questionnaireId, 2);
            var third = new QuestionnaireIdentity(questionnaireId, 3);
            var fourth = new QuestionnaireIdentity(questionnaireId, 4);
            var translations = Create.Storage.InMemorySqlitePlainStorage<TranslationInstance>();
            var documents = new Mock<IPlainKeyValueStorage<QuestionnaireDocument>>();
            var questionnaireStorage = new Mock<IQuestionnaireStorage>();
            var options = new Mock<IOptionsRepository>();
            var assemblies = new Mock<IQuestionnaireAssemblyAccessor>();
            var storeException = new InvalidOperationException("disk full");
            assemblies.Setup(x => x.StoreAssembly(questionnaireId, failed.Version, It.IsAny<string>())).Throws(storeException);
            var service = CreateService(questionnaireStorage.Object, assemblies.Object, options.Object, translations, documents.Object);

            Import(service, first);
            var act = () => service.ImportQuestionnaire(failed, Create.Entity.QuestionnaireDocumentWithOneChapter(), "assembly",
                new[] { new TranslationDto { TranslationId = Guid.NewGuid(), QuestionnaireEntityId = Guid.NewGuid(), Value = "t" } },
                Array.Empty<ReusableCategoriesDto>());

            act.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(storeException);
            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, failed.Version), Times.Once);
            documents.Verify(x => x.Remove(failed.ToString()), Times.Once);
            assemblies.Verify(x => x.RemoveAssembly(questionnaireId, failed.Version), Times.Once);
            options.Verify(x => x.RemoveOptionsForQuestionnaire(failed), Times.Exactly(2));
            var failedQuestionnaireId = failed.ToString();
            translations.Where(x => x.QuestionnaireId == failedQuestionnaireId).Should().BeEmpty();

            Import(service, third);
            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, first.Version), Times.Never);

            Import(service, fourth);
            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, first.Version), Times.Once);
            questionnaireStorage.Verify(x => x.DeleteQuestionnaireDocument(questionnaireId, third.Version), Times.Never);
        }

        private static void Import(QuestionnaireImportService service, QuestionnaireIdentity identity)
            => service.ImportQuestionnaire(identity, Create.Entity.QuestionnaireDocumentWithOneChapter(),
                "assembly", Array.Empty<TranslationDto>(), Array.Empty<ReusableCategoriesDto>());

        private static QuestionnaireImportService CreateService(
            IQuestionnaireStorage questionnaireStorage = null,
            IQuestionnaireAssemblyAccessor assemblyAccessor = null,
            IOptionsRepository optionsRepository = null,
            IPlainStorage<TranslationInstance> translations = null,
            IPlainKeyValueStorage<QuestionnaireDocument> documents = null)
            => new QuestionnaireImportService(
                questionnaireStorage ?? Mock.Of<IQuestionnaireStorage>(),
                assemblyAccessor ?? Mock.Of<IQuestionnaireAssemblyAccessor>(),
                optionsRepository ?? Mock.Of<IOptionsRepository>(),
                translations ?? Create.Storage.InMemorySqlitePlainStorage<TranslationInstance>(),
                documents ?? Mock.Of<IPlainKeyValueStorage<QuestionnaireDocument>>());
    }
}
