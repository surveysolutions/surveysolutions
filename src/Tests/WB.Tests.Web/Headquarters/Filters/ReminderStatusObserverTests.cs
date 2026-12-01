using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.UI.Headquarters.Controllers.Api.WebInterview;
using WB.UI.Headquarters.Filters;

namespace WB.Tests.Web.Headquarters.Filters
{
    [TestFixture]
    public class ReminderStatusObserverTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void when_checking_reminder_status_observers_are_blocked(bool isObserving)
        {
            var user = new Mock<IAuthorizedUser>();
            user.Setup(x => x.IsObserving).Returns(isObserving);
            using var services = new ServiceCollection().AddSingleton(user.Object).BuildServiceProvider();
            var http = new DefaultHttpContext { RequestServices = services };
            var descriptor = new ControllerActionDescriptor
            {
                MethodInfo = typeof(WebInterviewSettingsApiController).GetMethod(
                    nameof(WebInterviewSettingsApiController.SendRemindersNowStatus))
            };
            var context = new ActionExecutingContext(new ActionContext(http, new RouteData(), descriptor),
                Array.Empty<IFilterMetadata>(), new Dictionary<string, object>(), new object());

            new ObservingNotAllowedActionFilter().OnActionExecuting(context);

            if (isObserving)
                Assert.That(context.Result, Is.InstanceOf<ViewResult>()
                    .And.Property(nameof(ViewResult.StatusCode)).EqualTo(StatusCodes.Status403Forbidden));
            else
                Assert.That(context.Result, Is.Null);
        }
    }
}
