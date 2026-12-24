using System;
using System.IO;
using System.Threading.Tasks;
using System.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Invitations;
using WB.UI.Headquarters.Services.Impl;

namespace WB.Tests.Web.Headquarters
{
    [TestOf(typeof(WebInterviewEmailRenderer))]
    public class EmailTextViewTests
    {
        [Test]
        public async Task when_rendering_right_to_left_text_email_should_keep_unicode_and_mark_only_prose()
        {
            var text = await RenderAsync(new EmailParams
            {
                IsRightToLeft = true,
                Subject = "دعوة & <ب>",
                MainText = HttpUtility.HtmlEncode("مرحبا\n\"é\" &lt;"),
                PasswordDescription = "كلمة المرور",
                Password = "a&b7",
                LinkText = "ابدأ",
                Link = "https://example.org/start?a=1&b=2",
                SenderName = "المرسل",
                Address = "العنوان"
            });

            Assert.That(text, Contains.Substring("\u200Fدعوة & <ب>\n").Using(StringComparison.Ordinal));
            Assert.That(text, Contains.Substring("\u200Fمرحبا\n\u200F\"é\" &lt;\n").Using(StringComparison.Ordinal));
            Assert.That(text, Contains.Substring("\u200Fكلمة المرور\na&b7\n").Using(StringComparison.Ordinal));
            Assert.That(text, Contains.Substring("\u200Fابدأ\nhttps://example.org/start?a=1&b=2\n").Using(StringComparison.Ordinal));
            Assert.That(text, Contains.Substring("\u200Fالمرسل. العنوان\n").Using(StringComparison.Ordinal));
            Assert.That(text, Does.Not.Contain("&#").And.Not.Contain("<a"));
        }

        [Test]
        public async Task when_rendering_left_to_right_text_email_should_keep_unicode_without_marks()
        {
            var text = await RenderAsync(new EmailParams
            {
                Subject = "Приглашение",
                MainText = HttpUtility.HtmlEncode("Hello & welcome"),
                SenderName = "Zoë",
                Address = "Street"
            });

            Assert.That(text, Contains.Substring("Приглашение\n").Using(StringComparison.Ordinal));
            Assert.That(text, Contains.Substring("Hello & welcome\n").Using(StringComparison.Ordinal));
            Assert.That(text, Contains.Substring("Zoë. Street\n").Using(StringComparison.Ordinal));
            Assert.That(text.Contains('\u200F'), Is.False);
        }

        private static async Task<string> RenderAsync(EmailParams model)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddControllersWithViews().ConfigureApplicationPartManager(parts =>
            {
                parts.ApplicationParts.Clear();
                parts.ApplicationParts.Add(new CompiledRazorAssemblyPart(typeof(WebInterviewEmailRenderer).Assembly));
            });
            await using var app = builder.Build();
            using var scope = app.Services.CreateScope();
            var services = scope.ServiceProvider;

            var view = services.GetRequiredService<IRazorViewEngine>()
                .GetView(null, "/Views/WebEmails/EmailText.cshtml", isMainPage: true).View;
            var context = new ActionContext(new DefaultHttpContext { RequestServices = services }, new RouteData(), new ActionDescriptor());
            var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
            var tempData = new TempDataDictionary(context.HttpContext, services.GetRequiredService<ITempDataProvider>());
            await using var writer = new StringWriter();

            await view!.RenderAsync(new ViewContext(context, view, viewData, tempData, writer, new HtmlHelperOptions()));

            return writer.ToString().Replace("\r\n", "\n");
        }
    }
}
