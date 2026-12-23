using System;
using System.Collections.Generic;
using System.Linq;
using Main.Core.Entities.SubEntities;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Designer.Aggregates;
using WB.Core.BoundedContexts.Designer.Commands.Questionnaire.Categories;
using WB.Core.BoundedContexts.Designer.Commands.Questionnaire.Question;
using WB.Core.BoundedContexts.Designer.Implementation.Services.QuestionnairePostProcessors;
using WB.Core.BoundedContexts.Designer.Services;
using WB.Core.BoundedContexts.Designer.Translations;
using WB.Core.BoundedContexts.Designer.Views.Questionnaire.Edit;
using WB.Core.SharedKernels.Questionnaire.Translations;
using WB.Core.SharedKernels.Questionnaire.Categories;
using WB.Core.SharedKernels.QuestionnaireEntities;
using WB.Core.SharedKernels.SurveySolutions.Documents;

namespace WB.Tests.Unit.Designer.BoundedContexts.Designer.TranslationServiceTests
{
    [TestOf(typeof(TranslationPropagationState))]
    internal class TranslationPropagationTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void when_adding_question_should_propagate_only_when_enabled(bool enabled)
        {
            var questionnaireId = Guid.NewGuid();
            var groupId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var firstTranslation = Guid.NewGuid();
            var secondTranslation = Guid.NewGuid();
            var document = Create.QuestionnaireDocument(questionnaireId, children: new[] { Create.Group(groupId) });
            document.PropagateDefaultValuesToTranslations = enabled;
            document.Translations.Add(Create.Translation(firstTranslation));
            document.Translations.Add(Create.Translation(secondTranslation));
            var aggregate = Create.Questionnaire(Guid.NewGuid(), document);
            var db = Create.InMemoryDbContext();
            var service = Create.TranslationsService(db, Mock.Of<IQuestionnaireViewFactory>());
            var state = new TranslationPropagationState(service);

            state.Capture(aggregate);
            var question = Create.SingleOptionQuestion(questionId, title: "Question", answers: new List<Answer>
            {
                new Answer { AnswerValue = "1", AnswerText = "Option" }
            });
            question.Instructions = "Instruction";
            question.ValidationConditions = new List<ValidationCondition> { new ValidationCondition("true", "Message") };
            document.Add(question, groupId);
            state.Propagate(aggregate);

            var rows = db.TranslationInstances.ToList();
            Assert.That(rows.Count, Is.EqualTo(enabled ? 8 : 0));
            if (!enabled) return;
            Assert.That(rows.Select(x => x.TranslationId).Distinct(), Is.EquivalentTo(new[] { firstTranslation, secondTranslation }));
            Assert.That(rows.Select(x => x.Type).Distinct(), Is.EquivalentTo(new[]
            {
                TranslationType.Title, TranslationType.Instruction, TranslationType.OptionTitle, TranslationType.ValidationMessage
            }));
            Assert.That(rows.All(x => x.QuestionnaireEntityId == questionId), Is.True);
        }

        [Test]
        public void when_adding_fields_should_preserve_existing_translations_and_not_backfill_old_fields()
        {
            var questionnaireId = Guid.NewGuid();
            var groupId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var translationId = Guid.NewGuid();
            var otherTranslationId = Guid.NewGuid();
            var question = Create.TextQuestion(questionId, text: "Old title");
            var document = Create.QuestionnaireDocument(questionnaireId, children: new[] { Create.Group(groupId, children: new[] { question }) });
            document.PropagateDefaultValuesToTranslations = true;
            document.Translations.Add(Create.Translation(translationId));
            document.Translations.Add(Create.Translation(otherTranslationId));
            var aggregate = Create.Questionnaire(Guid.NewGuid(), document);
            var db = Create.InMemoryDbContext();
            db.TranslationInstances.Add(new TranslationInstance
            {
                Id = Guid.NewGuid(), QuestionnaireId = questionnaireId, QuestionnaireEntityId = questionId,
                TranslationId = translationId, Type = TranslationType.Instruction, Value = "Existing translation"
            });
            db.SaveChanges();
            var state = new TranslationPropagationState(Create.TranslationsService(db, Mock.Of<IQuestionnaireViewFactory>()));

            state.Capture(aggregate);
            question.QuestionText = "Changed title";
            question.Instructions = "New instruction";
            state.Propagate(aggregate);
            state.Propagate(aggregate);

            var rows = db.TranslationInstances.ToList();
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows.Single(x => x.TranslationId == translationId).Value, Is.EqualTo("Existing translation"));
            Assert.That(rows.Single(x => x.TranslationId == otherTranslationId).Value, Is.EqualTo("New instruction"));
            Assert.That(rows.All(x => x.Type == TranslationType.Instruction), Is.True);
        }

        [Test]
        public void when_command_processors_are_resolved_should_share_the_snapshot_and_expose_command_methods()
        {
            var groupId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var translationId = Guid.NewGuid();
            var document = Create.QuestionnaireDocument(Guid.NewGuid(), children: new[] { Create.Group(groupId) });
            document.PropagateDefaultValuesToTranslations = true;
            document.Translations.Add(Create.Translation(translationId));
            var aggregate = Create.Questionnaire(Guid.NewGuid(), document);
            var db = Create.InMemoryDbContext();
            var service = Create.TranslationsService(db, Mock.Of<IQuestionnaireViewFactory>());
            using var provider = new ServiceCollection()
                .AddSingleton<IDesignerTranslationService>(service)
                .AddScoped<TranslationPropagationState>()
                .AddTransient(typeof(TranslationPropagationPreProcessor<>))
                .AddTransient(typeof(TranslationPropagationPostProcessor<>))
                .BuildServiceProvider();
            using var scope = provider.CreateScope();
            var pre = scope.ServiceProvider.GetRequiredService<TranslationPropagationPreProcessor<AddDefaultTypeQuestion>>();
            var post = scope.ServiceProvider.GetRequiredService<TranslationPropagationPostProcessor<AddDefaultTypeQuestion>>();
            var command = new AddDefaultTypeQuestion(document.PublicKey, questionId, groupId, "New", Guid.NewGuid());

            var preMethod = pre.GetType().GetMethod("Process", new[] { typeof(Questionnaire), typeof(AddDefaultTypeQuestion) });
            var postMethod = post.GetType().GetMethod("Process", new[] { typeof(Questionnaire), typeof(AddDefaultTypeQuestion) });
            Assert.That(preMethod, Is.Not.Null);
            Assert.That(postMethod, Is.Not.Null);
            preMethod.Invoke(pre, new object[] { aggregate, command });
            document.Add(Create.TextQuestion(questionId, text: "New"), groupId);
            postMethod.Invoke(post, new object[] { aggregate, command });

            Assert.That(db.TranslationInstances.Single().Value, Is.EqualTo("New"));
        }

        [Test]
        public void when_replacing_categories_should_preserve_existing_translations_and_fill_new_options()
        {
            var questionnaireId = Guid.NewGuid();
            var oldId = Guid.NewGuid();
            var newId = Guid.NewGuid();
            var translationId = Guid.NewGuid();
            var document = Create.QuestionnaireDocument(questionnaireId);
            document.Translations.Add(Create.Translation(translationId));
            var db = Create.InMemoryDbContext();
            db.TranslationInstances.Add(new TranslationInstance
            {
                Id = Guid.NewGuid(), QuestionnaireId = questionnaireId, QuestionnaireEntityId = oldId,
                TranslationId = translationId, Type = TranslationType.Categories,
                TranslationIndex = "1", Value = "Translated"
            });
            db.SaveChanges();
            var fields = new[]
            {
                new TranslationInstance { QuestionnaireId = questionnaireId, QuestionnaireEntityId = newId,
                    Type = TranslationType.Categories, TranslationIndex = "1", Value = "Original" },
                new TranslationInstance { QuestionnaireId = questionnaireId, QuestionnaireEntityId = newId,
                    Type = TranslationType.Categories, TranslationIndex = "2", Value = "New option" }
            };
            var service = Create.TranslationsService(db, Mock.Of<IQuestionnaireViewFactory>());

            service.PropagateDefaultValues(document, fields, oldId, newId);
            service.PropagateDefaultValues(document, fields, oldId, newId);

            var rows = db.TranslationInstances.Where(x => x.QuestionnaireEntityId == newId).ToList();
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows.Single(x => x.TranslationIndex == "1").Value, Is.EqualTo("Translated"));
            Assert.That(rows.Single(x => x.TranslationIndex == "2").Value, Is.EqualTo("New option"));
        }

        [Test]
        public void when_category_command_replaces_a_list_should_propagate_using_the_previous_id()
        {
            var questionnaireId = Guid.NewGuid();
            var responsibleId = Guid.NewGuid();
            var oldId = Guid.NewGuid();
            var newId = Guid.NewGuid();
            var translationId = Guid.NewGuid();
            var document = Create.QuestionnaireDocument(questionnaireId);
            document.PropagateDefaultValuesToTranslations = true;
            document.Translations.Add(Create.Translation(translationId));
            document.Categories.Add(new Categories { Id = oldId, Name = "Options" });
            var aggregate = Create.Questionnaire(responsibleId, document);
            var db = Create.InMemoryDbContext();
            db.TranslationInstances.Add(new TranslationInstance
            {
                Id = Guid.NewGuid(), QuestionnaireId = questionnaireId, QuestionnaireEntityId = oldId,
                TranslationId = translationId, Type = TranslationType.Categories,
                TranslationIndex = "1", Value = "Translated"
            });
            db.SaveChanges();
            var categories = new Mock<IReusableCategoriesService>();
            categories.Setup(x => x.GetCategoriesById(questionnaireId, oldId))
                .Returns(new[] { new CategoriesItem { Id = 1, Text = "Original" } }.AsQueryable());
            categories.Setup(x => x.GetCategoriesById(questionnaireId, newId))
                .Returns(new[] { new CategoriesItem { Id = 1, Text = "Original" }, new CategoriesItem { Id = 2, Text = "New" } }.AsQueryable());
            var state = new TranslationPropagationState(Create.TranslationsService(db, Mock.Of<IQuestionnaireViewFactory>(), categories.Object));
            var command = new AddOrUpdateCategories(questionnaireId, responsibleId, newId, "Options", oldId);

            state.Capture(aggregate, command);
            aggregate.AddOrUpdateCategories(command);
            state.Propagate(aggregate, command);

            var rows = db.TranslationInstances.Where(x => x.QuestionnaireEntityId == newId).ToList();
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows.Single(x => x.TranslationIndex == "1").Value, Is.EqualTo("Translated"));
            Assert.That(rows.Single(x => x.TranslationIndex == "2").Value, Is.EqualTo("New"));
        }
    }
}
