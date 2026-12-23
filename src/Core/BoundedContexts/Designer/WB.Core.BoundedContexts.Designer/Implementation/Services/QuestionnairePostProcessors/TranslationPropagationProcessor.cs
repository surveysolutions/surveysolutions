using System;
using System.Collections.Generic;
using System.Linq;
using WB.Core.BoundedContexts.Designer.Aggregates;
using WB.Core.BoundedContexts.Designer.Commands.Questionnaire;
using WB.Core.BoundedContexts.Designer.Commands.Questionnaire.Base;
using WB.Core.BoundedContexts.Designer.Commands.Questionnaire.Categories;
using WB.Core.BoundedContexts.Designer.Translations;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.Questionnaire.Translations;

namespace WB.Core.BoundedContexts.Designer.Implementation.Services.QuestionnairePostProcessors
{
    internal class TranslationPropagationState
    {
        private readonly IDesignerTranslationService translations;
        private HashSet<(Guid EntityId, TranslationType Type, string? Index)>? existingFields;
        private bool includeCategories;

        public TranslationPropagationState(IDesignerTranslationService translations)
        {
            this.translations = translations;
        }

        public void Capture(Questionnaire aggregate, QuestionnaireCommand? command = null)
        {
            var document = aggregate.QuestionnaireDocument;
            this.existingFields = null;
            if (!document.PropagateDefaultValuesToTranslations || !document.Translations.Any())
                return;

            this.includeCategories = command is AddOrUpdateCategories or PasteAfter or PasteInto;
            this.existingFields = this.translations.GetFromQuestionnaire(document, this.includeCategories)
                .Where(x => !string.IsNullOrWhiteSpace(x.Value))
                .Select(x => (x.QuestionnaireEntityId, x.Type, x.TranslationIndex))
                .ToHashSet();
        }

        public void Propagate(Questionnaire aggregate, QuestionnaireCommand? command = null)
        {
            var document = aggregate.QuestionnaireDocument;
            if (this.existingFields == null || !document.PropagateDefaultValuesToTranslations)
                return;

            var previousFields = this.existingFields;
            this.existingFields = null;
            var newFields = this.translations.GetFromQuestionnaire(document, this.includeCategories)
                .Where(x => !string.IsNullOrWhiteSpace(x.Value)
                    && !previousFields.Contains((x.QuestionnaireEntityId, x.Type, x.TranslationIndex)))
                .ToList();

            var categories = command as AddOrUpdateCategories;
            this.translations.PropagateDefaultValues(document, newFields, categories?.OldCategoriesId, categories?.CategoriesId);
        }
    }

    internal class TranslationPropagationPreProcessor<TCommand> : ICommandPreProcessor<Questionnaire, TCommand>
        where TCommand : QuestionnaireCommand
    {
        private readonly TranslationPropagationState state;

        public TranslationPropagationPreProcessor(TranslationPropagationState state) => this.state = state;

        public void Process(Questionnaire aggregate, TCommand command) => this.state.Capture(aggregate, command);
    }

    internal class TranslationPropagationPostProcessor<TCommand> : ICommandPostProcessor<Questionnaire, TCommand>
        where TCommand : QuestionnaireCommand
    {
        private readonly TranslationPropagationState state;

        public TranslationPropagationPostProcessor(TranslationPropagationState state) => this.state = state;

        public void Process(Questionnaire aggregate, TCommand command) => this.state.Propagate(aggregate, command);
    }
}
