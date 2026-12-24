using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using reCAPTCHA.AspNetCore;
using WB.Enumerator.Native.WebInterview;
using WB.Core.BoundedContexts.Headquarters.Assignments;
using WB.Core.BoundedContexts.Headquarters.CalendarEvents;
using WB.Core.BoundedContexts.Headquarters.DataExport.Security;
using WB.Core.BoundedContexts.Headquarters.Invitations;
using WB.Core.BoundedContexts.Headquarters.ValueObjects;
using WB.Core.BoundedContexts.Headquarters.Views.Interview;
using WB.Core.BoundedContexts.Headquarters.Views.User;
using WB.Core.BoundedContexts.Headquarters.WebInterview;
using WB.Core.GenericSubdomains.Portable.ServiceLocation;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.Infrastructure.Domain;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.Infrastructure.Services;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using Identity = WB.Core.SharedKernels.DataCollection.Identity;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.Services;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Assignment;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Infrastructure.Native.Storage;
using WB.Tests.Abc;
using WB.UI.Headquarters.Code;
using WB.UI.Headquarters.Controllers;
using WB.UI.Headquarters.Models.WebInterview;
using WB.UI.Shared.Web.Captcha;
using WB.UI.Shared.Web.Services;

namespace WB.Tests.Unit.Applications.Headquarters
{
    [TestFixture]
    [TestOf(typeof(WebInterviewController))]
    public class WebInterviewControllerTests
    {
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void when_cover_is_empty_should_redirect_to_first_displayed_section_or_completion(bool hasEnabledSection, bool useCoverRoute)
        {
            const string interviewId = "11111111111111111111111111111111";
            var cover = Guid.NewGuid();
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var questionnaire = new Mock<IQuestionnaire>();
            questionnaire.Setup(q => q.IsCoverPageSupported).Returns(true);
            questionnaire.Setup(q => q.GetFirstSectionId()).Returns(first);
            questionnaire.Setup(q => q.IsCoverPage(cover)).Returns(true);
            questionnaire.Setup(q => q.GetAllSections()).Returns(new[] { cover, first, second });
            questionnaire.Setup(q => q.GetPrefilledEntities()).Returns(new List<Guid>().AsReadOnly());
            var interview = new Mock<IStatefulInterview>();
            interview.Setup(i => i.IsEnabled(It.IsAny<Identity>())).Returns(hasEnabledSection);
            interview.Setup(i => i.IsEnabled(It.Is<Identity>(identity => identity.Id == cover))).Returns(true);
            interview.Setup(i => i.OrderForDisplay(null, It.IsAny<IEnumerable<Identity>>()))
                .Returns((Identity parent, IEnumerable<Identity> items) => items.Reverse().ToArray());
            var repository = Mock.Of<IStatefulInterviewRepository>(r => r.Get(interviewId) == interview.Object);
            var controller = CreateControllerForCaptchaTest(CaptchaProviderType.None, "", repository, questionnaire.Object);
            UrlActionContext target = null;
            var url = new Mock<IUrlHelper>();
            url.Setup(u => u.Action(It.IsAny<UrlActionContext>()))
                .Callback<UrlActionContext>(context => target = context).Returns("url");
            controller.Url = url.Object;

            var result = useCoverRoute
                ? controller.Cover(interviewId)
                : controller.Section(interviewId, cover.ToString("N"));

            Assert.That(result, Is.InstanceOf<RedirectResult>());
            Assert.That(target.Action, Is.EqualTo(hasEnabledSection ? "Section" : "Complete"));
            if (hasEnabledSection)
                Assert.That(target.Values.ToString(), Does.Contain(second.ToString("N")));
        }

        [Test]
        public void when_requested_section_is_disabled_and_cover_is_not_supported_should_redirect_to_first_displayed_section()
        {
            const string interviewId = "10000000000000000000000000000001";
            var sectionIds = Enumerable.Range(1, 8).Select(i => Guid.Parse($"00000000-0000-0000-0000-{i:D12}")).ToArray();
            var document = Create.Entity.QuestionnaireDocument(children: sectionIds.Select(id =>
            {
                var section = Create.Entity.Group(id);
                section.RandomizeOrder = true;
                return section;
            }).ToArray());
            var interview = SetUp.StatefulInterview(document);
            interview.SetId(Guid.Parse(interviewId));
            var order = interview.OrderForDisplay(null, sectionIds.Select(id => Create.Identity(id))).ToArray();
            interview.GetGroup(order[0]).Disable();
            var repository = Mock.Of<IStatefulInterviewRepository>(r => r.Get(interviewId) == interview);
            var controller = CreateControllerForCaptchaTest(CaptchaProviderType.None, "", repository);
            UrlActionContext target = null;
            var url = new Mock<IUrlHelper>();
            url.Setup(u => u.Action(It.IsAny<UrlActionContext>()))
                .Callback<UrlActionContext>(context => target = context).Returns("url");
            controller.Url = url.Object;

            controller.Section(interviewId, order[0].ToString());

            Assert.That(order[1].Id, Is.Not.EqualTo(sectionIds.First(id => id != order[0].Id)));
            Assert.That(target.Action, Is.EqualTo("Section"));
            Assert.That(target.Values.ToString(), Does.Contain(order[1].ToString()));
        }

        [TestCase(1, "11111111111111111111111111111111")]
        [TestCase(100, "11111111111111111111111111111111")]
        public void when_start_interview_should_save_info_in_session(int quantity, string interviewId)
        {
            var controller = CreateController(quantity, interviewId);

            controller.Start("invitation");

            Assert.That(controller.HttpContext.Session.Keys.Count(), Is.EqualTo(1));
            var sessionKey = controller.HttpContext.Session.Keys.Single();
            Assert.That(sessionKey.StartsWith("WebInterview-"), Is.True);
            Assert.That(controller.HttpContext.Session.Get<bool>(sessionKey), Is.EqualTo(true));
        }

        [TestCase(1, "11111111111111111111111111111111")]
        [TestCase(100, "11111111111111111111111111111111")]
        public void when_resume_interview_should_save_info_in_session(int quantity, string interviewId)
        {
            var controller = CreateController(quantity, interviewId);

            controller.Resume(interviewId, "returnUrl");

            Assert.That(controller.HttpContext.Session.Get<bool>($"WebInterview-{interviewId}"), Is.EqualTo(true));
        }

        [TestCase(CaptchaProviderType.Recaptcha, false)]
        [TestCase(CaptchaProviderType.RecaptchaV3, true)]
        public void when_start_interview_with_recaptcha_captcha_type_then_start_model_should_have_site_key_and_correct_v3_flag(
            CaptchaProviderType captchaType, bool expectedUseV3)
        {
            const string siteKey = "test-site-key";
            var controller = CreateControllerForCaptchaTest(captchaType, siteKey);

            var result = controller.Start("invitation") as ViewResult;

            var model = result?.Model as StartWebInterview;
            Assert.That(model, Is.Not.Null);
            Assert.That(model!.RecaptchaSiteKey, Is.EqualTo(siteKey));
            Assert.That(model.UseRecaptchaV3, Is.EqualTo(expectedUseV3));
        }

        [Test]
        public void when_start_interview_with_no_captcha_type_then_start_model_should_not_have_recaptcha_site_key()
        {
            var controller = CreateControllerForCaptchaTest(CaptchaProviderType.None, "test-site-key");

            var result = controller.Start("invitation") as ViewResult;

            var model = result?.Model as StartWebInterview;
            Assert.That(model, Is.Not.Null);
            Assert.That(model!.RecaptchaSiteKey, Is.Null);
            Assert.That(model.UseRecaptchaV3, Is.False);
        }

        [Test]
        public void when_resume_interview_with_recaptcha_v3_then_resume_model_should_have_v3_flag()
        {
            const string interviewId = "11111111111111111111111111111111";
            var questionnaireIdentity = new QuestionnaireIdentity(Guid.NewGuid(), 1);
            var interview = Mock.Of<IStatefulInterview>(i =>
                i.QuestionnaireIdentity == questionnaireIdentity
                && i.CurrentResponsibleId == Guid.NewGuid());
            var statefulInterviewRepository = Mock.Of<IStatefulInterviewRepository>(r =>
                r.Get(interviewId) == interview);
            var controller = CreateControllerForCaptchaTest(
                CaptchaProviderType.RecaptchaV3,
                "test-site-key",
                statefulInterviewRepository);

            var getResumeModel = typeof(WebInterviewController).GetMethod("GetResumeModel",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var model = getResumeModel?.Invoke(controller, new object[] { interviewId }) as ResumeWebInterview;
            Assert.That(model, Is.Not.Null);
            Assert.That(model!.UseRecaptchaV3, Is.True);
        }

        [Test]
        public void when_starting_closed_assignment_should_throw_expired_for_stale_cached_invitation()
        {
            var controller = CreateController(100, null,
                invitationAssignmentStatus: AssignmentStatus.Open,
                currentAssignmentStatus: AssignmentStatus.Closed);

            var exception = Assert.Throws<InterviewAccessException>(() => controller.Start("invitation"));

            Assert.That(exception?.Reason, Is.EqualTo(InterviewAccessExceptionReason.InterviewExpired));
        }

        [Test]
        public async Task when_posting_start_for_closed_assignment_should_throw_expired_for_stale_cached_invitation()
        {
            var controller = CreateController(100, null,
                invitationAssignmentStatus: AssignmentStatus.Open,
                currentAssignmentStatus: AssignmentStatus.Closed);

            var exception = await Assert.ThrowsAsync<InterviewAccessException>(() => controller.StartPost("invitation", string.Empty));

            Assert.That(exception.Reason, Is.EqualTo(InterviewAccessExceptionReason.InterviewExpired));
        }

        [Test]
        public async Task when_posting_start_and_password_resolved_invitation_is_missing_should_throw_not_found()
        {
            var controller = CreateController(100, null, returnNullInvitationByPassword: true);

            var exception = await Assert.ThrowsAsync<InterviewAccessException>(() => controller.StartPost("invitation", string.Empty));

            Assert.That(exception.Reason, Is.EqualTo(InterviewAccessExceptionReason.InterviewNotFound));
        }

        [Test]
        public async Task when_posting_start_and_live_and_cached_assignment_are_missing_should_throw_not_found()
        {
            var controller = CreateController(100, null,
                includeInvitationAssignment: false,
                includeCurrentAssignment: false);

            var exception = await Assert.ThrowsAsync<InterviewAccessException>(() => controller.StartPost("invitation", string.Empty));

            Assert.That(exception.Reason, Is.EqualTo(InterviewAccessExceptionReason.InterviewNotFound));
        }

        private WebInterviewController CreateController(int quantity, string interviewId,
            AssignmentStatus invitationAssignmentStatus = AssignmentStatus.Open,
            AssignmentStatus currentAssignmentStatus = AssignmentStatus.Open,
            bool returnNullInvitationByPassword = false,
            bool includeInvitationAssignment = true,
            bool includeCurrentAssignment = true)
        {
            var invitationAssignment = includeInvitationAssignment
                ? Mock.Of<Assignment>(a =>
                    a.Id == 3
                    && a.WebMode == true
                    && a.Quantity == quantity
                    && a.Status == invitationAssignmentStatus)
                : null;

            var currentAssignment = includeCurrentAssignment
                ? Mock.Of<Assignment>(a =>
                    a.Id == 3
                    && a.WebMode == true
                    && a.Quantity == quantity
                    && a.Status == currentAssignmentStatus)
                : null;

            Invitation CreateInvitation(Assignment assignment) => Mock.Of<Invitation>(i =>
                i.InterviewId == interviewId
                && i.AssignmentId == 3
                && i.Assignment == assignment
                && i.IsWithAssignmentResolvedByPassword() == true

                && i.Interview == Mock.Of<InterviewSummary>(s =>
                    s.GetInterviewProperties() == new InterviewProperties
                    {
                        Mode = InterviewMode.CAWI, 
                        Status = InterviewStatus.InterviewerAssigned
                    }
                && s.Status == InterviewStatus.InterviewerAssigned));

            var invitation = CreateInvitation(invitationAssignment);
            var invitationByTokenAndPassword = returnNullInvitationByPassword ? null : invitation;

            var o = (object)invitation;

            var memoryCache = new Mock<IMemoryCache>();
            memoryCache.Setup(m => m.TryGetValue(It.IsAny<object>(), out o))
                .Returns(true);

            var config = Mock.Of<WebInterviewConfig>(c => c.Started == true
                && c.SingleResponse == true); 
            var webInterviewConfigProvider = Mock.Of<IWebInterviewConfigProvider>(c =>
                c.Get(It.IsAny<QuestionnaireIdentity>()) == config);
            
            var user = Mock.Of<UserViewLite>();
            var usersRepository = Mock.Of<IUserViewFactory>(u => u.GetUser(It.IsAny<Guid>()) == user);

            var assignmentsService = Mock.Of<IAssignmentsService>(a => a.GetAssignment(invitation.AssignmentId) == currentAssignment);
            var invitationService = Mock.Of<IInvitationService>(i =>
                i.GetInvitationByTokenAndPassword(It.IsAny<string>(), It.IsAny<string>()) == invitationByTokenAndPassword);
            
            var statefulInterviewRepository = Mock.Of<IStatefulInterviewRepository>(r => r.Get(interviewId) == Mock.Of<IStatefulInterview>());

            var controller = new WebInterviewController(
                Mock.Of<ICommandService>(),
                webInterviewConfigProvider,
                statefulInterviewRepository,
                usersRepository,
                Mock.Of<IInterviewUniqueKeyGenerator>(),
                Mock.Of<ICaptchaProvider>(),
                assignmentsService,
                invitationService,
                Mock.Of<INativeReadSideStorage<InterviewSummary>>(),
                Mock.Of<IInvitationMailingService>(),
                Mock.Of<IPlainKeyValueStorage<EmailProviderSettings>>(),
                Mock.Of<IOptions<RecaptchaSettings>>(),
                Mock.Of<IOptions<CaptchaConfig>>(),
                Mock.Of<IServiceLocator>(),
                Mock.Of<IQuestionnaireStorage>(),
                Mock.Of<IInScopeExecutor>(),
                memoryCache.Object,
                calendarEventService: Mock.Of<ICalendarEventService>(),
                webInterviewConfigProvider: Mock.Of<IWebInterviewConfigProvider>() ,
                webInterviewLinkProvider: Mock.Of<IWebInterviewLinkProvider>());
            var request = new Mock<HttpRequest>();
            request.SetupGet(r => r.Cookies).Returns(Mock.Of<IRequestCookieCollection>());
            request.SetupGet(r => r.Form).Returns(new FormCollection(new Dictionary<string, StringValues>()));

            var response = new Mock<HttpResponse>();
            response.SetupGet(r => r.Cookies).Returns(Mock.Of<IResponseCookies>());

            controller.ControllerContext.HttpContext = Mock.Of<HttpContext>(c =>
                c.Session == new MockHttpSession()
                && c.Request == request.Object
                && c.Response == response.Object);
            if (interviewId != null)
            {
                var cookieAssignmentId = invitationAssignment != null ? invitationAssignment.Id : 3;
                Mock.Get(request.Object.Cookies)
                    .Setup(c => c[$"InterviewId-{cookieAssignmentId}"])
                    .Returns(interviewId);
            }
            controller.Url = Mock.Of<IUrlHelper>(x => x.Action(It.IsAny<UrlActionContext>()) == "url");

            return controller;
        }

        /// <summary>
        /// Creates a controller for testing captcha-related start model fields.
        /// Uses quantity=1 and UseCaptcha=true so the Start action renders the start page
        /// (instead of auto-redirecting) and populates the model with captcha info.
        /// </summary>
        private WebInterviewController CreateControllerForCaptchaTest(
            CaptchaProviderType captchaType,
            string siteKey,
            IStatefulInterviewRepository statefulInterviewRepository = null,
            IQuestionnaire questionnaireOverride = null)
        {
            var assignment = Mock.Of<Assignment>(a =>
                a.Id == 999
                && a.WebMode == true
                && a.Quantity == 1);

            // No existing interview (InterviewId == null) so no early redirect
            var invitation = Mock.Of<Invitation>(i =>
                i.InterviewId == null
                && i.Assignment == assignment
                && i.IsWithAssignmentResolvedByPassword() == true);

            var o = (object)invitation;
            var memoryCache = new Mock<IMemoryCache>();
            memoryCache.Setup(m => m.TryGetValue(It.IsAny<object>(), out o)).Returns(true);

            // UseCaptcha = true causes the Start action to show the form (not redirect)
            var webInterviewConfig = new WebInterviewConfig { Started = true, UseCaptcha = captchaType != CaptchaProviderType.None };
            var configProvider = Mock.Of<IWebInterviewConfigProvider>(c =>
                c.Get(It.IsAny<QuestionnaireIdentity>()) == webInterviewConfig);

            var questionnaire = questionnaireOverride ?? Mock.Of<IQuestionnaire>(q => q.Title == "Test Questionnaire");
            var questionnaireStorage = Mock.Of<IQuestionnaireStorage>(s =>
                s.GetQuestionnaire(It.IsAny<QuestionnaireIdentity>(), It.IsAny<string>()) == questionnaire
                && s.GetQuestionnaireOrThrow(It.IsAny<QuestionnaireIdentity>(), It.IsAny<string>()) == questionnaire);

            var recaptchaSettings = Options.Create(new RecaptchaSettings { SiteKey = siteKey });
            var captchaConfig = Options.Create(new CaptchaConfig { CaptchaType = captchaType });

            var controller = new WebInterviewController(
                Mock.Of<ICommandService>(),
                configProvider,
                statefulInterviewRepository ?? Mock.Of<IStatefulInterviewRepository>(),
                Mock.Of<IUserViewFactory>(),
                Mock.Of<IInterviewUniqueKeyGenerator>(),
                Mock.Of<ICaptchaProvider>(),
                Mock.Of<IAssignmentsService>(),
                Mock.Of<IInvitationService>(),
                Mock.Of<INativeReadSideStorage<InterviewSummary>>(),
                Mock.Of<IInvitationMailingService>(),
                Mock.Of<IPlainKeyValueStorage<EmailProviderSettings>>(),
                recaptchaSettings,
                captchaConfig,
                Mock.Of<IServiceLocator>(),
                questionnaireStorage,
                Mock.Of<IInScopeExecutor>(),
                memoryCache.Object,
                calendarEventService: Mock.Of<ICalendarEventService>(),
                webInterviewConfigProvider: Mock.Of<IWebInterviewConfigProvider>(),
                webInterviewLinkProvider: Mock.Of<IWebInterviewLinkProvider>());

            controller.ControllerContext.HttpContext = Mock.Of<HttpContext>(c =>
                c.Session == new MockHttpSession()
                && c.Request == Mock.Of<HttpRequest>(r => r.Cookies == Mock.Of<IRequestCookieCollection>())
                && c.Response == Mock.Of<HttpResponse>(r => r.Cookies == Mock.Of<IResponseCookies>()));
            controller.Url = Mock.Of<IUrlHelper>(x => x.Action(It.IsAny<UrlActionContext>()) == "url");

            return controller;
        }
    }
}
