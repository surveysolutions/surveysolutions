using System;
using System.Collections.Generic;
using System.Linq;
using Main.Core.Documents;
using Main.Core.Entities.SubEntities;
using Main.Core.Entities.SubEntities.Question;
using WB.Core.BoundedContexts.Tester.Services;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection.Implementation.Accessors;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure.Storage;
using WB.Core.SharedKernels.Enumerator.Views;
using WB.Core.SharedKernels.Questionnaire.Documents;
using WB.Core.SharedKernels.Questionnaire.Translations;
using WB.Core.SharedKernels.SurveySolutions.ReusableCategories;

namespace WB.Core.BoundedContexts.Tester.Implementation.Services
{
    public class QuestionnaireImportService : IQuestionnaireImportService
    {
        private readonly IQuestionnaireStorage questionnaireRepository;
        private readonly IQuestionnaireAssemblyAccessor questionnaireAssemblyFileAccessor;
        private readonly IOptionsRepository optionsRepository;
        private readonly IPlainStorage<TranslationInstance> translationsStorage;
        private readonly IPlainKeyValueStorage<QuestionnaireDocument> questionnaireDocumentStorage;

        private const int KeptVersionsCount = 2;
        private readonly Dictionary<Guid, List<QuestionnaireIdentity>> importedVersions = new Dictionary<Guid, List<QuestionnaireIdentity>>();
        private readonly Dictionary<QuestionnaireIdentity, int> retainedVersions = new Dictionary<QuestionnaireIdentity, int>();

        public QuestionnaireImportService(IQuestionnaireStorage questionnaireRepository, 
            IQuestionnaireAssemblyAccessor questionnaireAssemblyFileAccessor, 
            IOptionsRepository optionsRepository,
            IPlainStorage<TranslationInstance> translationsStorage,
            IPlainKeyValueStorage<QuestionnaireDocument> questionnaireDocumentStorage)
        {
            this.questionnaireRepository = questionnaireRepository;
            this.questionnaireAssemblyFileAccessor = questionnaireAssemblyFileAccessor;
            this.optionsRepository = optionsRepository;
            this.translationsStorage = translationsStorage;
            this.questionnaireDocumentStorage = questionnaireDocumentStorage;
        }

        public void ImportQuestionnaire(QuestionnaireIdentity questionnaireIdentity,
            QuestionnaireDocument questionnaireDocument,
            string supportingAssembly,
            TranslationDto[] translations,
            ReusableCategoriesDto[] reusableCategories)
        {
            try
            {
                this.StoreQuestionnaireResources(questionnaireIdentity, questionnaireDocument, supportingAssembly, translations, reusableCategories);
            }
            catch
            {
                this.RollbackFailedImport(questionnaireIdentity);
                throw;
            }

            lock (this.importedVersions)
            {
                if (!this.importedVersions.TryGetValue(questionnaireIdentity.QuestionnaireId, out var versions))
                {
                    versions = new List<QuestionnaireIdentity>();
                    this.importedVersions.Add(questionnaireIdentity.QuestionnaireId, versions);
                }

                if (!versions.Contains(questionnaireIdentity))
                    versions.Add(questionnaireIdentity);

                this.RemoveObsoleteVersions(questionnaireIdentity.QuestionnaireId);
            }
        }

        private void StoreQuestionnaireResources(QuestionnaireIdentity questionnaireIdentity,
            QuestionnaireDocument questionnaireDocument,
            string supportingAssembly,
            TranslationDto[] translations,
            ReusableCategoriesDto[] reusableCategories)
        {
            this.optionsRepository.RemoveOptionsForQuestionnaire(questionnaireIdentity);

            var questionsWithLongOptionsList = questionnaireDocument.Find<ICategoricalQuestion>(
                x => x.CascadeFromQuestionId.HasValue || (x.IsFilteredCombobox ?? false)).ToList();

            foreach (var question in questionsWithLongOptionsList)
            {
                var questionTranslations = translations.Where(x => x.QuestionnaireEntityId == question.PublicKey).ToList();

                this.optionsRepository.StoreOptionsForQuestion(questionnaireIdentity, question.PublicKey, question.Answers, questionTranslations);

                //remove original answers after saving
                //to save resources
                question.Answers = new List<Answer>();
            }

            foreach (var category in reusableCategories)
            {
                var categoriesTranslations = translations.Where(x => x.QuestionnaireEntityId == category.Id).ToList();
                this.optionsRepository.StoreOptionsForCategory(questionnaireIdentity, category.Id, category.Options, categoriesTranslations);
            }

            var questionsWithLongOptionsIds = questionsWithLongOptionsList.Select(x => x.PublicKey).ToHashSet();
            var reusableCategoriesIds = questionnaireDocument.Categories.Select(x => x.Id).ToHashSet();

            List<TranslationInstance> filteredTranslations = translations
                .Except(x => questionsWithLongOptionsIds.Contains(x.QuestionnaireEntityId) && x.Type == TranslationType.OptionTitle)
                .Except(x => reusableCategoriesIds.Contains(x.QuestionnaireEntityId) && x.Type == TranslationType.OptionTitle)
                .Select(translationDto => new TranslationInstance
                {
                    QuestionnaireId = questionnaireIdentity.ToString(),
                    TranslationId = translationDto.TranslationId,
                    QuestionnaireEntityId = translationDto.QuestionnaireEntityId,
                    Type = translationDto.Type,
                    TranslationIndex = translationDto.TranslationIndex,
                    Value = translationDto.Value,
                    Id = Guid.NewGuid().FormatGuid()
                }).ToList();

            var questionnaireId = questionnaireIdentity.ToString();
            this.translationsStorage.Remove(this.translationsStorage.Where(x => x.QuestionnaireId == questionnaireId));
            this.translationsStorage.Store(filteredTranslations);

            this.questionnaireRepository.StoreQuestionnaire(questionnaireIdentity.QuestionnaireId, questionnaireIdentity.Version, questionnaireDocument);

            this.questionnaireAssemblyFileAccessor.StoreAssembly(questionnaireIdentity.QuestionnaireId, questionnaireIdentity.Version, supportingAssembly);
        }

        private void RollbackFailedImport(QuestionnaireIdentity questionnaireIdentity)
        {
            lock (this.importedVersions)
            {
                if (this.importedVersions.TryGetValue(questionnaireIdentity.QuestionnaireId, out var versions)
                    && versions.Contains(questionnaireIdentity))
                    return;
            }

            try
            {
                this.RemoveQuestionnaire(questionnaireIdentity);
            }
            catch
            {
                //keep original import exception
            }
        }

        public void RetainQuestionnaire(QuestionnaireIdentity questionnaireIdentity)
        {
            lock (this.importedVersions)
            {
                this.retainedVersions.TryGetValue(questionnaireIdentity, out var count);
                this.retainedVersions[questionnaireIdentity] = count + 1;
            }
        }

        public void ReleaseQuestionnaire(QuestionnaireIdentity questionnaireIdentity)
        {
            lock (this.importedVersions)
            {
                if (!this.retainedVersions.TryGetValue(questionnaireIdentity, out var count))
                    return;

                if (count == 1)
                    this.retainedVersions.Remove(questionnaireIdentity);
                else
                    this.retainedVersions[questionnaireIdentity] = count - 1;

                this.RemoveObsoleteVersions(questionnaireIdentity.QuestionnaireId);
            }
        }

        private void RemoveObsoleteVersions(Guid questionnaireId)
        {
            if (!this.importedVersions.TryGetValue(questionnaireId, out var versions))
                return;

            var obsolete = versions.Take(Math.Max(0, versions.Count - KeptVersionsCount))
                .Where(identity => !this.retainedVersions.ContainsKey(identity)).ToList();
            foreach (var identity in obsolete)
            {
                this.RemoveQuestionnaire(identity);
                versions.Remove(identity);
            }
        }

        private void RemoveQuestionnaire(QuestionnaireIdentity questionnaireIdentity)
        {
            var questionnaireId = questionnaireIdentity.ToString();

            this.optionsRepository.RemoveOptionsForQuestionnaire(questionnaireIdentity);
            this.translationsStorage.Remove(this.translationsStorage.Where(x => x.QuestionnaireId == questionnaireId));
            this.questionnaireRepository.DeleteQuestionnaireDocument(questionnaireIdentity.QuestionnaireId, questionnaireIdentity.Version);
            this.questionnaireDocumentStorage.Remove(questionnaireId);
            this.questionnaireAssemblyFileAccessor.RemoveAssembly(questionnaireIdentity.QuestionnaireId, questionnaireIdentity.Version);
        }
    }
}
