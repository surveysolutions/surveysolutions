using System;
using System.Linq;
using Main.Core.Documents;
using Main.Core.Entities.Composite;
using Main.Core.Entities.SubEntities;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.BoundedContexts.Headquarters.Views.ChangeStatus;
using WB.Core.BoundedContexts.Headquarters.Views.Interview;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.Utils;
using WB.Core.SharedKernels.SurveySolutions.Documents;
using WB.Enumerator.Native.WebInterview;
using WB.Enumerator.Native.WebInterview.Models;
using WB.Tests.Abc;

using WB.UI.Headquarters.API.WebInterview;
using WB.UI.Headquarters.Controllers.Api.WebInterview;
using WB.UI.Headquarters.Services;

namespace WB.Tests.Unit.Applications.Headquarters.WebInterview
{
    [TestOf(typeof(Enumerator.Native.WebInterview.WebInterview))]
    public class WebInterview_TableMode_Tests
    {
        [Test]
        public void GetSectionEntities_for_section_with_table_roster_should_return_correct_entities_list()
        {
            var sectionId = Guid.NewGuid();
            var rosterId = Guid.NewGuid();
            var intQuestionId = Guid.NewGuid();

            var questionnaireDocument = Create.Entity.QuestionnaireDocumentWithOneChapter(sectionId, new IComposite[]
            {
                Create.Entity.FixedRoster(rosterId, displayMode: RosterDisplayMode.Table, fixedTitles: new FixedRosterTitle[]
                {
                    Create.Entity.FixedTitle(1, "1"),
                    Create.Entity.FixedTitle(2, "2"),
                }, children: new IComposite[]
                {
                    Create.Entity.NumericIntegerQuestion(intQuestionId)
                })
            });
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            var webInterview = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var entities = webInterview.GetSectionEntities(statefulInterview.Id, sectionId.FormatGuid());

            Assert.That(entities.Length, Is.EqualTo(2));
            Assert.That(entities[0].EntityType, Is.EqualTo(InterviewEntityType.TableRoster.ToString()));
            Assert.That(entities[0].Identity, Is.EqualTo(rosterId.FormatGuid()));
            Assert.That(entities[1].EntityType, Is.EqualTo(InterviewEntityType.NavigationButton.ToString()));
        }      
               
        [Test]
        public void GetSectionEntities_for_entities_with_supervisor_questions_in_table_roster_should_return_correct_questions_set()
        {
            var sectionId = Guid.NewGuid();
            var rosterId = Guid.NewGuid();
            var intQuestionId = Guid.NewGuid();

            var questionnaireDocument = Create.Entity.QuestionnaireDocumentWithOneChapter(sectionId, new IComposite[]
            {
                Create.Entity.FixedRoster(rosterId, displayMode: RosterDisplayMode.Table, fixedTitles: new FixedRosterTitle[]
                {
                    Create.Entity.FixedTitle(1, "1"),
                    Create.Entity.FixedTitle(2, "2"),
                }, children: new IComposite[]
                {
                    Create.Entity.NumericIntegerQuestion(intQuestionId),
                    Create.Entity.TextQuestion(scope: QuestionScope.Supervisor),
                    Create.Entity.TextQuestion(scope: QuestionScope.Hidden),
                    Create.Entity.TextQuestion(scope: QuestionScope.Headquarter),
                })
            });
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            var webInterview = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var entities = webInterview.GetSectionEntities(statefulInterview.Id, sectionId.FormatGuid());

            Assert.That(entities.Length, Is.EqualTo(2));
            Assert.That(entities[0].EntityType, Is.EqualTo(InterviewEntityType.TableRoster.ToString()));
            Assert.That(entities[0].Identity, Is.EqualTo(rosterId.FormatGuid()));
            Assert.That(entities[1].EntityType, Is.EqualTo(InterviewEntityType.NavigationButton.ToString()));
        }      
        
        [Test]
        public void GetEntitiesDetails_for_entities_section_with__table_roster_should_return_correct_entities()
        {
            var sectionId = Guid.NewGuid();
            var rosterId = Guid.NewGuid();
            var intQuestionId = Guid.NewGuid();

            var questionnaireDocument = Create.Entity.QuestionnaireDocumentWithOneChapter(sectionId, new IComposite[]
            {
                Create.Entity.FixedRoster(rosterId, displayMode: RosterDisplayMode.Table, fixedTitles: new FixedRosterTitle[]
                {
                    Create.Entity.FixedTitle(1, "1"),
                    Create.Entity.FixedTitle(2, "2"),
                }, children: new IComposite[]
                {
                    Create.Entity.NumericIntegerQuestion(intQuestionId)
                })
            });
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            var webInterview = CreateInterviewDataController(statefulInterview, questionnaireDocument);
            var ids = Identity.Create(rosterId, RosterVector.Empty).ToString().ToEnumerable().ToArray();

            var entities = webInterview.GetEntitiesDetails(statefulInterview.Id, ids, null);

            Assert.That(entities.Length, Is.EqualTo(3));
            Assert.That(entities[0].Id, Is.EqualTo(rosterId.FormatGuid()));
            Assert.That(entities[1].Id, Is.EqualTo(Identity.Create(intQuestionId, Create.RosterVector(1)).ToString()));
            Assert.That(entities[2].Id, Is.EqualTo(Identity.Create(intQuestionId, Create.RosterVector(2)).ToString()));
        }

        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        [TestCase(false, false, true)]
        public void Matrix_roster_randomizes_answer_options_per_instance(bool multi, bool review, bool nested)
        {
            var rosterId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var codes = Enumerable.Range(1, 10).ToArray();
            IQuestion question = multi
                ? Create.Entity.MultipleOptionsQuestion(questionId, answers: codes)
                : Create.Entity.SingleOptionQuestion(questionId, answerCodes: codes.Select(x => (decimal)x).ToArray());
            question.RandomizeAnswerOptions = true;
            IComposite roster = Create.Entity.FixedRoster(rosterId, displayMode: RosterDisplayMode.Matrix,
                fixedTitles: Enumerable.Range(1, 3).Select(x => Create.Entity.FixedTitle(x, x.ToString())).ToArray(),
                children: new IComposite[] { question });
            if (nested)
                roster = Create.Entity.FixedRoster(fixedTitles: new[] { Create.Entity.FixedTitle(5, "5") },
                    children: new[] { roster });
            var doc = Create.Entity.QuestionnaireDocumentWithOneChapter(children: new[] { roster });
            var questionnaire = Create.Entity.PlainQuestionnaire(doc);
            var interview = SetUp.StatefulInterview(doc);
            var factory = Web.Create.Service.WebInterviewInterviewEntityFactory();
            var rosterIdentity = Identity.Create(rosterId, nested ? Create.RosterVector(5) : RosterVector.Empty);

            var result = (TableOrMatrixRoster)factory.GetEntityDetails(rosterIdentity.ToString(), interview, questionnaire, review, false);
            var repeated = (TableOrMatrixRoster)factory.GetEntityDetails(rosterIdentity.ToString(), interview, questionnaire, review, false);

            Assert.That(result.Questions.Single().RandomizeAnswerOptions, Is.True);
            Assert.That(result.Instances, Has.Length.EqualTo(3));
            foreach (var instance in result.Instances)
            {
                var vector = Identity.Parse(instance.Id).RosterVector;
                var expected = codes.OrderBy(code => RandomizedItemsOrder.GetAnswerOptionSortKey(
                    RandomizedItemsOrder.GetSeed(interview.Id), questionId, vector, code)).ThenBy(code => code);
                var actual = instance.RandomizedOptions[questionId.FormatGuid()];
                Assert.That(actual, Is.EqualTo(expected));
                Assert.That(actual, Is.EqualTo(repeated.Instances.Single(x => x.Id == instance.Id)
                    .RandomizedOptions[questionId.FormatGuid()]));
            }
        }

        [Test]
        public void Matrix_roster_without_randomized_options_keeps_shared_options()
        {
            var rosterId = Guid.NewGuid();
            var doc = Create.Entity.QuestionnaireDocumentWithOneChapter(children: new IComposite[]
            {
                Create.Entity.FixedRoster(rosterId, displayMode: RosterDisplayMode.Matrix,
                    fixedTitles: new[] { Create.Entity.FixedTitle(1, "1") },
                    children: new IComposite[] { Create.Entity.SingleOptionQuestion() })
            });
            var questionnaire = Create.Entity.PlainQuestionnaire(doc);
            var interview = SetUp.StatefulInterview(doc);
            var factory = Web.Create.Service.WebInterviewInterviewEntityFactory();

            var result = (TableOrMatrixRoster)factory.GetEntityDetails(
                Identity.Create(rosterId, RosterVector.Empty).ToString(), interview, questionnaire, false, false);

            Assert.That(result.Questions.Single().RandomizeAnswerOptions, Is.False);
            Assert.That(result.Questions.Single().Options.Select(option => option.Value), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(result.Instances.Single().RandomizedOptions, Is.Null);
        }

        [Test]
        public void GetNavigationButtonState_for_group_inside_table_roster_should_return_to_parent_of_plain_roster()
        {
            var sectionId = Guid.NewGuid();
            var groupId = Guid.NewGuid();
            var intQuestionId = Guid.NewGuid();

            var questionnaireDocument = Create.Entity.QuestionnaireDocumentWithOneChapter(sectionId, new IComposite[]
            {
                Create.Entity.FixedRoster(displayMode: RosterDisplayMode.Table, fixedTitles: new FixedRosterTitle[]
                {
                    Create.Entity.FixedTitle(1, "1"),
                    Create.Entity.FixedTitle(2, "2"),
                }, 
                children: new IComposite[]
                {
                    Create.Entity.Group(groupId, children:new IComposite[]
                    {
                        Create.Entity.NumericIntegerQuestion(intQuestionId)
                    })
                })
            });
            var plainQuestionnaire = Create.Entity.PlainQuestionnaire(questionnaireDocument);
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            var webInterview = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var navigationButtonState = webInterview.GetNavigationButtonState(statefulInterview.Id, Create.Identity(groupId, Create.RosterVector(1)).ToString(), Create.Identity(groupId, Create.RosterVector(1)).ToString(), plainQuestionnaire);

            Assert.That(navigationButtonState.Type, Is.EqualTo(ButtonType.Parent));
            Assert.That(navigationButtonState.Target, Is.EqualTo(Create.Identity(sectionId, Create.RosterVector()).ToString()));
        }


        [Test]
        public void GetCoverInfo_for_entities_with_comments_placed_in_table_roster_should_return_correct_parent_link()
        {
            var sectionId = Guid.NewGuid();
            var groupId = Guid.NewGuid();
            var intQuestionId = Guid.NewGuid();
            var currentUserId = Guid.NewGuid();

            var questionnaireDocument = Create.Entity.QuestionnaireDocumentWithOneChapter(sectionId, new IComposite[]
            {
                Create.Entity.Group(groupId, children: new IComposite[]
                {
                    Create.Entity.FixedRoster(displayMode: RosterDisplayMode.Table, fixedTitles: new FixedRosterTitle[]
                    {
                        Create.Entity.FixedTitle(1, "1"),
                        Create.Entity.FixedTitle(2, "2"),
                    }, children: new IComposite[]
                    {
                        Create.Entity.NumericIntegerQuestion(intQuestionId)
                    })
                })
            });
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            statefulInterview.CommentAnswer(currentUserId, intQuestionId, Create.RosterVector(1), DateTimeOffset.UtcNow, "comment");
            var webInterview = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var coverInfo = webInterview.GetCoverInfo(statefulInterview.Id);

            Assert.That(coverInfo.EntitiesWithComments.Length, Is.EqualTo(1));
            Assert.That(coverInfo.EntitiesWithComments.Single().Id, Is.EqualTo(Create.Identity(intQuestionId, Create.RosterVector(1)).ToString()));
            Assert.That(coverInfo.EntitiesWithComments.Single().ParentId, Is.EqualTo(groupId.FormatGuid()));
        }

        private InterviewDataController CreateInterviewDataController(IStatefulInterview statefulInterview,
            QuestionnaireDocument questionnaireDocument)
        {
            var statefulInterviewRepository = Create.Fake.StatefulInterviewRepositoryWith(statefulInterview);
            var questionnaireStorage = SetUp.QuestionnaireRepositoryWithOneQuestionnaire(Create.Entity.PlainQuestionnaire(questionnaireDocument));
            var webInterviewInterviewEntityFactory = Web.Create.Service.WebInterviewInterviewEntityFactory();

            var controller = new InterviewDataController(questionnaireStorage,
                statefulInterviewRepository,
                Mock.Of<IWebInterviewNotificationService>(),
                webInterviewInterviewEntityFactory,
                Mock.Of<IAuthorizedUser>(),
                Mock.Of<IInterviewOverviewService>(),
                Mock.Of<IStatefulInterviewSearcher>(),
                Mock.Of<IInterviewFactory>(),
                Mock.Of<IChangeStatusFactory>(),
                Mock.Of<IInterviewBrokenPackagesService>(),
                Mock.Of<IQuestionnaireSettings>());

            return controller;
        }
    }
}
