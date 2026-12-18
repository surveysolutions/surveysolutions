using System;
using System.Linq;
using Main.Core.Documents;
using Main.Core.Entities.Composite;
using Main.Core.Entities.SubEntities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void Table_roster_with_randomized_children_displays_each_instance_in_its_own_order(bool review, bool nested)
        {
            var sectionId = Id.gA;
            var rosterId = Id.gB;
            var first = Create.Entity.NumericIntegerQuestion(Id.g1, variable: "q1", hideIfDisabled: true);
            var second = Create.Entity.NumericIntegerQuestion(Id.g2, variable: "q2");
            var fixedQuestion = Create.Entity.NumericIntegerQuestion(Id.g3, variable: "q3");
            var third = Create.Entity.NumericIntegerQuestion(Id.g4, variable: "q4");
            var fourth = Create.Entity.NumericIntegerQuestion(Id.g5, variable: "q5");
            first.RandomizeOrder = second.RandomizeOrder = third.RandomizeOrder = fourth.RandomizeOrder = true;
            var children = new[] { first, second, fixedQuestion, third, fourth };
            var roster = Create.Entity.FixedRoster(rosterId, displayMode: RosterDisplayMode.Table,
                fixedTitles: new[] { Create.Entity.FixedTitle(1), Create.Entity.FixedTitle(2) }, children: children);
            roster.RandomizeOrder = true;
            IComposite parent = roster;
            if (nested)
                parent = Create.Entity.FixedRoster(Id.gC, variable: "outer_roster", fixedTitles: new[] { Create.Entity.FixedTitle(5) },
                    children: new IComposite[] { roster });
            var doc = Create.Entity.QuestionnaireDocumentWithOneChapter(sectionId, new[] { parent });
            var interview = SetUp.StatefulInterview(doc);
            interview.SetId(Id.gD);
            var controller = CreateInterviewDataController(interview, doc, review);
            var sectionIdentity = nested ? Create.Identity(Id.gC, Create.RosterVector(5)) : Create.Identity(sectionId);
            var instances = interview.GetUnderlyingInterviewerEntities(sectionIdentity).ToArray();
            var entities = controller.GetSectionEntities(interview.Id, sectionIdentity.ToString());
            var expected = instances.SelectMany(instance => new[] { instance }.Concat(
                review ? interview.GetUnderlyingEntitiesForReview(instance)
                       : interview.GetUnderlyingInterviewerEntities(instance)))
                .Select(x => x.ToString()).Concat(new[] { "NavigationButton" });

            Assert.That(entities.Select(x => x.Identity), Is.EqualTo(expected));
            Assert.That(entities.Count(x => x.EntityType == InterviewEntityType.GroupTitle.ToString()), Is.EqualTo(2));
            Assert.That(entities.Count(x => x.EntityType == InterviewEntityType.Integer.ToString()), Is.EqualTo(10));
            Assert.That(entities.Any(x => x.EntityType == InterviewEntityType.TableRoster.ToString()), Is.False);
            Assert.That(controller.GetSectionEntities(interview.Id, sectionIdentity.ToString()).Select(x => x.Identity),
                Is.EqualTo(entities.Select(x => x.Identity)));
            var details = controller.GetEntitiesDetails(interview.Id, entities.Take(entities.Length - 1).Select(x => x.Identity).ToArray());
            Assert.That(details.Select(x => x.Id), Is.EqualTo(entities.Take(entities.Length - 1).Select(x => x.Identity)));
            var instanceOrders = instances.Select(instance => entities
                .Where(x => x.Identity != "NavigationButton")
                .Select(x => Identity.Parse(x.Identity))
                .Where(x => x.RosterVector.Equals(instance.RosterVector) && x.Id != rosterId)
                .Select(x => x.Id).ToArray()).ToArray();
            Assert.That(instanceOrders[0], Is.Not.EqualTo(instanceOrders[1]));
            foreach (var ids in instanceOrders)
            {
                Assert.That(ids[2], Is.EqualTo(fixedQuestion.PublicKey));
            }
            var disabled = Identity.Create(first.PublicKey, instances[0].RosterVector);
            interview.Apply(Create.Event.QuestionsDisabled(new[] { disabled }));
            Assert.That(controller.GetSectionEntities(interview.Id, sectionIdentity.ToString()).Select(x => x.Identity),
                Is.EqualTo(entities.Select(x => x.Identity)));
            var disabledDetails = controller.GetEntitiesDetails(interview.Id, new[] { disabled.ToString() }).Single();
            Assert.That(disabledDetails.IsDisabled, Is.True);
            Assert.That(disabledDetails.HideIfDisabled, Is.True);
            interview.Apply(Create.Event.QuestionsEnabled(disabled));
            Assert.That(controller.GetSectionEntities(interview.Id, sectionIdentity.ToString()).Select(x => x.Identity),
                Is.EqualTo(entities.Select(x => x.Identity)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Randomized_table_questions_follow_disabled_instance_visibility(bool hideIfDisabled)
        {
            var question = Create.Entity.NumericIntegerQuestion(Id.g1);
            question.RandomizeOrder = true;
            var roster = Create.Entity.FixedRoster(Id.gB, displayMode: RosterDisplayMode.Table,
                fixedTitles: new[] { Create.Entity.FixedTitle(1) }, children: new IComposite[] { question });
            roster.HideIfDisabled = hideIfDisabled;
            var doc = Create.Entity.QuestionnaireDocumentWithOneChapter(Id.gA, new IComposite[] { roster });
            var interview = SetUp.StatefulInterview(doc);
            var controller = CreateInterviewDataController(interview, doc);
            var vector = Create.RosterVector(1);
            var instance = interview.GetGroup(Create.Identity(Id.gB, vector));
            var ids = new[] { Create.Identity(Id.g1, vector).ToString() };

            instance.Disable();
            var child = controller.GetEntitiesDetails(interview.Id, ids).Single();
            Assert.That(child.IsDisabled, Is.True);
            Assert.That(child.HideIfDisabled, Is.EqualTo(hideIfDisabled));

            instance.Enable();
            interview.Apply(Create.Event.QuestionsDisabled(new[] { Create.Identity(Id.g1, vector) }));
            Assert.That(controller.GetEntitiesDetails(interview.Id, ids).Single().HideIfDisabled, Is.False);
        }

        [Test]
        public void Table_roster_with_randomized_children_tracks_added_and_removed_instances()
        {
            var first = Create.Entity.NumericIntegerQuestion(Id.g1, variable: "q1");
            var second = Create.Entity.NumericIntegerQuestion(Id.g2, variable: "q2");
            first.RandomizeOrder = second.RandomizeOrder = true;
            var roster = Create.Entity.NumericRoster(Id.gB, rosterSizeQuestionId: Id.g3, displayMode: RosterDisplayMode.Table,
                children: new IComposite[] { first, second });
            var doc = Create.Entity.QuestionnaireDocumentWithOneChapter(Id.gA,
                Create.Entity.NumericIntegerQuestion(Id.g3, variable: "size"), roster);
            var interview = SetUp.StatefulInterview(doc);
            var controller = CreateInterviewDataController(interview, doc);

            var empty = controller.GetSectionEntities(interview.Id, Id.gA.FormatGuid());
            Assert.That(empty.Select(x => x.EntityType), Is.EqualTo(new[] { "Integer", "NavigationButton" }));

            interview.Apply(Create.Event.NumericIntegerQuestionAnswered(Id.g3, RosterVector.Empty, 1));
            var one = controller.GetSectionEntities(interview.Id, Id.gA.FormatGuid()).Select(x => x.Identity).ToArray();
            Assert.That(one.Length, Is.EqualTo(empty.Length + 3));
            interview.Apply(Create.Event.NumericIntegerQuestionAnswered(Id.g3, RosterVector.Empty, 2));
            var two = controller.GetSectionEntities(interview.Id, Id.gA.FormatGuid()).Select(x => x.Identity).ToArray();
            Assert.That(two.Length, Is.EqualTo(one.Length + 3));
            interview.Apply(Create.Event.NumericIntegerQuestionAnswered(Id.g3, RosterVector.Empty, 1));
            Assert.That(controller.GetSectionEntities(interview.Id, Id.gA.FormatGuid()).Select(x => x.Identity), Is.EqualTo(one));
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

            Assert.That(webInterview.GetPrefilledEntities(statefulInterview.Id).HasFeedback, Is.True);
            Assert.That(coverInfo.EntitiesWithComments.Length, Is.EqualTo(1));
            Assert.That(coverInfo.EntitiesWithComments.Single().Id, Is.EqualTo(Create.Identity(intQuestionId, Create.RosterVector(1)).ToString()));
            Assert.That(coverInfo.EntitiesWithComments.Single().ParentId, Is.EqualTo(groupId.FormatGuid()));
        }

        private InterviewDataController CreateInterviewDataController(IStatefulInterview statefulInterview,
            QuestionnaireDocument questionnaireDocument, bool review = false)
        {
            var statefulInterviewRepository = Create.Fake.StatefulInterviewRepositoryWith(statefulInterview);
            var questionnaireStorage = SetUp.QuestionnaireRepositoryWithOneQuestionnaire(Create.Entity.PlainQuestionnaire(questionnaireDocument));
            var webInterviewInterviewEntityFactory = Web.Create.Service.WebInterviewInterviewEntityFactory();

            var controller = new InterviewDataController(questionnaireStorage,
                statefulInterviewRepository,
                Mock.Of<IWebInterviewNotificationService>(),
                webInterviewInterviewEntityFactory,
                Mock.Of<IAuthorizedUser>(user => user.IsAuthenticated == review && user.IsAdministrator == review),
                Mock.Of<IInterviewOverviewService>(),
                Mock.Of<IStatefulInterviewSearcher>(),
                Mock.Of<IInterviewFactory>(),
                Mock.Of<IChangeStatusFactory>(),
                Mock.Of<IInterviewBrokenPackagesService>(),
                Mock.Of<IQuestionnaireSettings>());

            if (review)
            {
                var context = new DefaultHttpContext();
                context.Request.Headers["review"] = "true";
                controller.ControllerContext = new ControllerContext { HttpContext = context };
            }
            return controller;
        }
    }
}
