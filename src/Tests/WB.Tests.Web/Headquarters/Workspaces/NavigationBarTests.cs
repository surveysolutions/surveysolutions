using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.Infrastructure.Versions;
using WB.Infrastructure.Native.Workspaces;
using WB.UI.Headquarters.Controllers;

namespace WB.Tests.Web.Headquarters.Workspaces
{
    public class NavigationBarTests
    {
        [TestCase("administration", "Workspaces", "")]
        [TestCase("administration", "Workspaces", "/hq")]
        [TestCase("users", "UsersManagement", "")]
        [TestCase("users", "UsersManagement", "/hq")]
        [TestCase(WorkspaceConstants.DefaultWorkspaceName, "", "")]
        [TestCase(WorkspaceConstants.DefaultWorkspaceName, "", "/hq")]
        public async Task when_rendering_navigation_should_link_logo_to_workspace_home(
            string workspace, string homeController, string pathBase)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(Mock.Of<IWebHostEnvironment>());
            services.AddSingleton<DiagnosticListener>(new DiagnosticListener("test"));
            services.AddSingleton<DiagnosticSource>(s => s.GetRequiredService<DiagnosticListener>());
            services.AddControllersWithViews().AddApplicationPart(typeof(WorkspacesController).Assembly);
            services.AddSingleton(Mock.Of<IAuthorizedUser>(u => u.IsAdministrator == true));
            services.AddSingleton(Mock.Of<IProductVersion>());
            var workspaceContext = new WorkspaceContext(workspace, workspace) { PathBase = pathBase };
            services.AddSingleton(Mock.Of<IWorkspaceContextAccessor>(a =>
                a.CurrentWorkspace() == workspaceContext));
            using var provider = services.BuildServiceProvider();
            var app = new ApplicationBuilder(provider);
            app.UseRouting();
            using var writer = new StringWriter();
            app.Use(async (HttpContext context, RequestDelegate next) =>
            {
                var actionContext = new ActionContext(context, context.GetRouteData(), new ActionDescriptor());
                var view = provider.GetRequiredService<IRazorViewEngine>()
                    .GetView(null, "/Views/Shared/NavigationBar.cshtml", false).View;
                var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
                {
                    ["UserWorkspacesList"] = Array.Empty<WorkspaceContext>()
                };
                var viewContext = new ViewContext(actionContext, view, viewData,
                    new TempDataDictionary(context, Mock.Of<ITempDataProvider>()), writer, new HtmlHelperOptions());

                await view.RenderAsync(viewContext);
            });
            app.UseEndpoints(endpoints =>
                endpoints.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}"));
            var context = new DefaultHttpContext { RequestServices = provider };
            context.Request.PathBase = pathBase + "/" + workspace;
            context.Request.Path = "/Administration/Diagnostics";

            await app.Build()(context);

            var expectedUrl = $"{pathBase}/{workspace}/{homeController}".TrimEnd('/');
            writer.ToString().Should().Contain($"class=\"logo\" href=\"{expectedUrl}\"");
        }
    }
}
