using System;
using System.Linq;
using DocumentFormat.OpenXml.Vml;
using Main.Core.Documents;
using Main.Core.Entities.Composite;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.BoundedContexts.Headquarters.Views.ChangeStatus;
using WB.Core.BoundedContexts.Headquarters.Views.Interview;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Enumerator.Native.WebInterview;
using WB.Enumerator.Native.WebInterview.Controllers;
using WB.Enumerator.Native.WebInterview.Models;
using WB.Tests.Abc;
using WB.UI.Headquarters.API.WebInterview;
using WB.UI.Headquarters.Services;

namespace WB.Tests.Web.Headquarters.Controllers.WebInterview
{
    public class InterviewDataControllerTests
    {
        
        [Test]
        public void GetNavigationButtonState_for_next_in_create_assignment_section_if_all_subsections_are_disabled()
        {
            var sectionId = Guid.NewGuid();
            var groupId = Guid.NewGuid();
            var intQuestionId = Guid.NewGuid();
            
            var questionnaireDocument = Abc.Create.Entity.QuestionnaireDocument(children: new IComposite[]
            {
                Abc.Create.Entity.Group(sectionId, enablementCondition:"1!=1",children: new IComposite[]
                {
                    Abc.Create.Entity.NumericIntegerQuestion(intQuestionId)
                    
                })
            });
            

            var plainQuestionnaire = Abc.Create.Entity.PlainQuestionnaire(questionnaireDocument);
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            
            statefulInterview.GetGroup(new Identity(sectionId, RosterVector.Empty)).Disable();
            
            var webInterview = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var navigationButtonState = webInterview.GetNavigationButtonState(statefulInterview.Id, null, "NavigationButton", plainQuestionnaire);

            Assert.That(navigationButtonState.Type, Is.EqualTo(ButtonType.Complete));
        }

        [Test]
        public void GetNavigationButtonState_for_randomized_sections_should_follow_display_order()
        {
            var sectionIds = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
            var sections = sectionIds.Select(id =>
            {
                var section = Abc.Create.Entity.Group(id, children: new IComposite[]
                {
                    Abc.Create.Entity.NumericIntegerQuestion(Guid.NewGuid())
                });
                section.RandomizeOrder = true;
                return (IComposite)section;
            }).ToArray();

            var questionnaireDocument = Abc.Create.Entity.QuestionnaireDocument(children: sections);
            var plainQuestionnaire = Abc.Create.Entity.PlainQuestionnaire(questionnaireDocument);
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            var webInterview = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var displayOrder = statefulInterview
                .OrderForDisplay(null, sectionIds.Select(id => Identity.Create(id, RosterVector.Empty)))
                .ToArray();

            var startButton = webInterview.GetNavigationButtonState(statefulInterview.Id, null, "NavigationButton", plainQuestionnaire);
            Assert.That(startButton.Type, Is.EqualTo(ButtonType.Start));
            Assert.That(startButton.Target, Is.EqualTo(displayOrder[0].ToString()));

            for (int i = 0; i < displayOrder.Length; i++)
            {
                var button = webInterview.GetNavigationButtonState(statefulInterview.Id, displayOrder[i].ToString(), "NavigationButton", plainQuestionnaire);

                if (i + 1 < displayOrder.Length)
                {
                    Assert.That(button.Type, Is.EqualTo(ButtonType.Next));
                    Assert.That(button.Target, Is.EqualTo(displayOrder[i + 1].ToString()));
                }
                else
                {
                    Assert.That(button.Type, Is.EqualTo(ButtonType.Complete));
                }
            }
        }

        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void Empty_cover_should_start_at_first_enabled_section_in_display_order(bool randomize, bool disableFirst)
        {
            var sectionIds = Enumerable.Range(1, 8)
                .Select(i => Guid.Parse($"00000000-0000-0000-0000-{i:D12}"))
                .ToArray();
            var sections = sectionIds.Select(id =>
            {
                var section = Abc.Create.Entity.Group(id, children: new IComposite[]
                {
                    Abc.Create.Entity.NumericIntegerQuestion(Guid.NewGuid())
                });
                section.RandomizeOrder = randomize;
                return (IComposite)section;
            }).ToArray();
            var questionnaireDocument = Abc.Create.Entity.QuestionnaireDocument(children: sections);
            var questionnaire = Abc.Create.Entity.PlainQuestionnaire(questionnaireDocument);
            var interview = SetUp.StatefulInterview(questionnaireDocument);
            interview.SetId(Guid.Parse("10000000-0000-0000-0000-000000000001"));
            interview.Apply(Abc.Create.Event.InterviewKeyAssigned());
            if (disableFirst)
                interview.GetGroup(Identity.Create(sectionIds[0], RosterVector.Empty)).Disable();

            var controller = CreateInterviewDataController(interview, questionnaireDocument);
            var displayOrder = interview.OrderForDisplay(null, sectionIds
                    .Select(id => Identity.Create(id, RosterVector.Empty))
                    .Where(interview.IsEnabled))
                .ToArray();
            var prefilled = controller.GetPrefilledEntities(interview.Id);
            var details = controller.GetInterviewDetails(interview.Id);
            var startButton = controller.GetNavigationButtonState(interview.Id, null, "NavigationButton", questionnaire);

            Assert.That(prefilled.HasAnyQuestions, Is.False);
            Assert.That(prefilled.HasFeedback, Is.False);
            if (randomize && !disableFirst)
                Assert.That(displayOrder[0].Id, Is.Not.EqualTo(sectionIds[0]));
            Assert.That(prefilled.FirstSectionId, Is.EqualTo(displayOrder[0].Id.FormatGuid()));
            Assert.That(details.FirstSectionId, Is.EqualTo(prefilled.FirstSectionId));
            Assert.That(startButton.Target, Is.EqualTo(displayOrder[0].ToString()));
            for (var i = 0; i < displayOrder.Length; i++)
            {
                var button = controller.GetNavigationButtonState(interview.Id, displayOrder[i].ToString(), "NavigationButton", questionnaire);
                Assert.That(button.Type, Is.EqualTo(i + 1 == displayOrder.Length ? ButtonType.Complete : ButtonType.Next));
                if (i + 1 < displayOrder.Length)
                    Assert.That(button.Target, Is.EqualTo(displayOrder[i + 1].ToString()));
            }
        }

        [Test]
        public void Legacy_cover_without_prefilled_questions_reports_supervisor_rejection()
        {
            var document = Abc.Create.Entity.QuestionnaireDocumentWithOneChapter(Id.gA,
                new IComposite[] { Abc.Create.Entity.NumericIntegerQuestion(Id.g1) });
            var interview = SetUp.StatefulInterview(document);
            interview.Apply(Abc.Create.Event.InterviewRejected(Id.gB, "Please revise"));
            var controller = CreateInterviewDataController(interview, document);

            var cover = controller.GetPrefilledEntities(interview.Id);

            Assert.That(cover.HasAnyQuestions, Is.False);
            Assert.That(cover.HasFeedback, Is.True);
        }

        [Test]
        public void First_section_is_null_when_all_sections_are_disabled()
        {
            var sectionId = Guid.NewGuid();
            var questionnaireDocument = Abc.Create.Entity.QuestionnaireDocument(children: new IComposite[]
            {
                Abc.Create.Entity.Group(sectionId, children: new IComposite[]
                {
                    Abc.Create.Entity.NumericIntegerQuestion(Guid.NewGuid())
                })
            });
            var interview = SetUp.StatefulInterview(questionnaireDocument);
            interview.Apply(Abc.Create.Event.InterviewKeyAssigned());
            interview.GetGroup(Identity.Create(sectionId, RosterVector.Empty)).Disable();
            var controller = CreateInterviewDataController(interview, questionnaireDocument);

            Assert.That(controller.GetPrefilledEntities(interview.Id).FirstSectionId, Is.Null);
            Assert.That(controller.GetInterviewDetails(interview.Id).FirstSectionId, Is.Null);
            Assert.That(controller.GetNavigationButtonState(interview.Id, null, "NavigationButton").Type, Is.EqualTo(ButtonType.Complete));
        }

        [TestCase("not-a-guid")]
        [TestCase("00000000-0000-0000-0000-000000000000")]
        public void GetFullSectionInfo_returns_empty_section_data_when_section_id_is_not_a_valid_identity(string invalidSectionId)
        {
            var questionnaireDocument = Abc.Create.Entity.QuestionnaireDocument();
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            var controller = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var section = controller.GetFullSectionInfo(statefulInterview.Id, invalidSectionId);

            Assert.That(section, Is.Not.Null);
            Assert.That(section.Entities, Is.Empty);
            Assert.That(section.Details, Is.Empty);
        }

        [Test]
        public void GetSectionEntities_returns_null_when_section_id_is_not_a_valid_identity()
        {
            var questionnaireDocument = Abc.Create.Entity.QuestionnaireDocument();
            var statefulInterview = SetUp.StatefulInterview(questionnaireDocument);
            var controller = CreateInterviewDataController(statefulInterview, questionnaireDocument);

            var entities = controller.GetSectionEntities(statefulInterview.Id, "not-a-guid");

            Assert.That(entities, Is.Null);
        }
        
        
        private InterviewDataController CreateInterviewDataController(IStatefulInterview statefulInterview, 
            QuestionnaireDocument questionnaireDocument)
        { 
            var statefulInterviewRepository = Abc.Create.Fake.StatefulInterviewRepositoryWith(statefulInterview);
            var questionnaireStorage = SetUp.QuestionnaireRepositoryWithOneQuestionnaire(Abc.Create.Entity.PlainQuestionnaire(questionnaireDocument));
            var webInterviewInterviewEntityFactory = Web.Create.Service.WebInterviewInterviewEntityFactory();

            var controller = new WB.UI.Headquarters.Controllers.Api.WebInterview.InterviewDataController(questionnaireStorage,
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
