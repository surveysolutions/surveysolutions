using System;
using System.Linq;
using FluentAssertions;
using Main.Core.Documents;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.CalendarEvents;
using WB.Core.BoundedContexts.Headquarters.Invitations;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.BoundedContexts.Headquarters.Views.Interview;
using WB.Core.BoundedContexts.Headquarters.Views.InterviewHistory;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.SurveyManagement.Web.Controllers;
using WB.Tests.Abc;

namespace WB.Tests.Unit.Applications.Headquarters
{
    [TestFixture]
    [TestOf(typeof(InterviewController))]
    public class InterviewControllerTests
    {
        private static readonly Guid InterviewId = Guid.Parse("10000000-0000-0000-0000-000000000001");

        [Test]
        public void when_cover_has_nothing_to_show_should_open_first_enabled_section_in_display_order()
        {
            var sectionIds = Enumerable.Range(1, 8).Select(i => Guid.Parse($"00000000-0000-0000-0000-{i:D12}")).ToArray();
            var document = Create.Entity.QuestionnaireDocument(children: sectionIds.Select(id =>
            {
                var section = Create.Entity.Group(id);
                section.RandomizeOrder = true;
                return section;
            }).ToArray());
            var interview = SetUp.StatefulInterview(document);
            interview.SetId(InterviewId);
            var controller = CreateController(document, interview);
            var order = interview.OrderForDisplay(null, sectionIds.Select(id => Create.Identity(id))).ToArray();

            order[0].Id.Should().NotBe(sectionIds[0]);
            foreach (var section in order)
            {
                GetRedirectedSection(controller).Should().Be(section.ToString());
                interview.GetGroup(section).Disable();
            }

            GetRedirectedSection(controller).Should().Be(sectionIds[0].ToString("N"));
        }

        [Test]
        public void when_supported_cover_has_nothing_to_show_should_skip_cover()
        {
            var coverId = Guid.NewGuid();
            var sectionId = Guid.NewGuid();
            var document = Create.Entity.QuestionnaireDocument(children: new[]
            {
                Create.Entity.Group(coverId),
                Create.Entity.Group(sectionId)
            });
            document.CoverPageSectionId = coverId;
            var controller = CreateController(document, SetUp.StatefulInterview(document));

            GetRedirectedSection(controller).Should().Be(sectionId.ToString("N"));
        }

        private static string GetRedirectedSection(InterviewController controller)
        {
            var result = controller.Cover(InterviewId).Should().BeOfType<RedirectToActionResult>().Subject;
            result.ActionName.Should().Be("Review");
            return (string)result.RouteValues["url"];
        }

        private static InterviewController CreateController(QuestionnaireDocument document, StatefulInterview interview)
        {
            var questionnaire = Create.Entity.PlainQuestionnaire(document);
            return new InterviewController(
                Mock.Of<IAuthorizedUser>(),
                Mock.Of<IAllInterviewsFactory>(),
                Mock.Of<IInterviewHistoryFactory>(),
                Mock.Of<IStatefulInterviewRepository>(r => r.Get(InterviewId.ToString("N")) == interview),
                Mock.Of<IQuestionnaireStorage>(s =>
                    s.GetQuestionnaire(It.IsAny<QuestionnaireIdentity>(), It.IsAny<string>()) == questionnaire),
                Mock.Of<ICalendarEventService>(),
                Mock.Of<IWebInterviewLinkProvider>());
        }
    }
}
