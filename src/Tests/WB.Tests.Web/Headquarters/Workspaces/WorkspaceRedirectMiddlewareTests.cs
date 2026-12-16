using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Main.Core.Entities.SubEntities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;
using Moq;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using WB.Core.BoundedContexts.Headquarters.DataExport;
using WB.Core.BoundedContexts.Headquarters.Views;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.Infrastructure.PlainStorage;
using WB.Infrastructure.Native.Workspaces;
using WB.UI.Headquarters.Code.Authentication;
using WB.UI.Headquarters.Code.Workspaces;
using WB.UI.Headquarters.Controllers;
using WB.UI.Headquarters.Controllers.Api;
using WB.UI.Headquarters.Controllers.Api.PublicApi;
using WB.UI.Headquarters.Services.Impl;

namespace WB.Tests.Web.Headquarters.Workspaces
{
    [TestOf(typeof(WorkspaceRedirectMiddleware))]
    public class WorkspaceRedirectMiddlewareTests
    {
        [Test]
        public async Task when_executing_request_that_is_not_in_workspace_Should_redirect_into_workspace()
        {
            string requestPath = "/Reports/SurveysAndStatuses";

            var middleware = CreateMiddleware();
            var userWorkspace = "primary";
            var httpContext = CreateHttpContext(requestPath,
                userClaimWorkspaces: new[] {userWorkspace},
                serverWorkspaces: new[] {userWorkspace});

            await middleware.Invoke(httpContext);

            httpContext.Response.Headers.Should()
                .Contain(HeaderNames.Location, $"/{userWorkspace}/Reports/SurveysAndStatuses");
            httpContext.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        }

        [Test]
        public async Task when_executing_request_with_cookie_to_workspace_that_user_has_access_should_redirect()
        {
            var cookieWorkspace = "2077";

            var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(cookieWorkspace));

            string requestPath = $"/Reports/SurveysAndStatuses";

            var middleware = CreateMiddleware();
            var httpContext = CreateHttpContext(requestPath,
                userClaimWorkspaces: new[] {cookieWorkspace},
                cookies: (WorkspaceInfoFilter.CookieName, base64));

            await middleware.Invoke(httpContext);

            httpContext.Response.Headers.Should().ContainKey(HeaderNames.Location);
            httpContext.Response.Headers["Location"].ToString().StartsWith("/" + cookieWorkspace);
            httpContext.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        }

        [Test]
        public async Task
            when_executing_request_with_cookie_to_workspace_that_user_has_no_access_should_redirect_to_other()
        {
            var cookieWorkspace = "2077";

            var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(cookieWorkspace));

            string requestPath = $"/Reports/SurveysAndStatuses";

            var middleware = CreateMiddleware();
            var httpContext = CreateHttpContext(requestPath,
                userClaimWorkspaces: new[] {"cyberpunk"},
                cookies: (WorkspaceInfoFilter.CookieName, base64));

            await middleware.Invoke(httpContext);

            httpContext.Response.Headers.Should().ContainKey(HeaderNames.Location);
            httpContext.Response.Headers["Location"].ToString().StartsWith("/cyberpunk");
            httpContext.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        }

        [Test]
        public async Task when_user_has_cookie_into_disabled_workspace_Should_redirect_to_enabled()
        {
            var cookieWorkspace = "2077";

            var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(cookieWorkspace));

            string requestPath = $"/Reports/SurveysAndStatuses";

            var middleware = CreateMiddleware();

            var httpContext = CreateHttpContext(requestPath,
                serverWorkspaces: new[] { "primary" },
                userClaimWorkspaces: new[] { "primary", "2077" },
                disabledWorkspaces: new[] { "2077" },
                cookies: (WorkspaceInfoFilter.CookieName, base64));

            await middleware.Invoke(httpContext);

            httpContext.Response.Headers.Should().ContainKey(HeaderNames.Location);
            var location = httpContext.Response.Headers[HeaderNames.Location];
            StringAssert.StartsWith("/primary", location);
        }

        [Test]
        public async Task when_executing_request_into_workspace_Should_not_redirect_anywhere()
        {
            var userWorkspace = "primary";

            string requestPath = $"/{userWorkspace}/Reports/SurveysAndStatuses";

            var middleware = CreateMiddleware();
            var httpContext = CreateHttpContext(
                requestPath,
                userClaimWorkspaces: new[] {userWorkspace},
                currentWorkspace: userWorkspace);

            await middleware.Invoke(httpContext);

            httpContext.Response.Headers.Should().NotContainKey(HeaderNames.Location);
            httpContext.Response.StatusCode.Should().NotBe(StatusCodes.Status302Found);
        }

        [Test]
        public async Task should_not_redirect_UnderConstruction_requests()
        {
            var userWorkspace = "primary";

            string requestPath = $"/UnderConstruction/request";

            var middleware = CreateMiddleware();
            var httpContext = CreateHttpContext(
                requestPath,
                userClaimWorkspaces: new[] { userWorkspace },
                currentWorkspace: userWorkspace);

            await middleware.Invoke(httpContext);

            httpContext.Response.Headers.Should().NotContainKey(HeaderNames.Location);
            httpContext.Response.StatusCode.Should().NotBe(StatusCodes.Status302Found);
        }

        [Test]
        public async Task when_executing_anonymous_request_to_public_url_should_redirect_default()
        {
            string requestPath = $"/WebInterview/Y6N4D3XY/Start";

            var middleware = CreateMiddleware();
            
            var endpoint = new Endpoint(context => null, 
                new EndpointMetadataCollection(
                    new AllowPrimaryWorkspaceFallbackAttribute(),
                    new AllowAnonymousAttribute()), null);

            var httpContext = new DefaultHttpContext();

            httpContext.Features[typeof(IEndpointFeature)] = new EndpointFeature()
            {
                Endpoint = endpoint
            };

            httpContext.Request.Path = requestPath;

            var workspacesCache = Create.Service.WorkspacesCache(null);

            var authorizedUser = new AuthorizedUser(
                Mock.Of<IHttpContextAccessor>(x => x.HttpContext == httpContext),
                workspacesCache);

            var workspacesAccessor = Mock.Of<IWorkspaceContextAccessor>(x => x.CurrentWorkspace() == null);

            httpContext.RequestServices = Mock.Of<IServiceProvider>(
                x => x.GetService(typeof(IWorkspaceContextAccessor)) == workspacesAccessor
                     && x.GetService(typeof(IAuthorizedUser)) == authorizedUser
                     && x.GetService(typeof(IWorkspacesCache)) == workspacesCache
            );
            
            await middleware.Invoke(httpContext);

            httpContext.Response.Headers.Should().ContainKey(HeaderNames.Location);
            var location = httpContext.Response.Headers[HeaderNames.Location];
            StringAssert.StartsWith("/primary", location);
        }

        [TestCase(UserRoles.Administrator, "/api/ReportDataApi/HeadquarterSurveysAndStatusesReport", "Cookie")]
        [TestCase(UserRoles.Headquarter, "/Reports/SurveysAndStatuses", "Cookie")]
        [TestCase(null, "/api/v1/interviews/123/pdf", null)]
        [TestCase(null, "/api/v1/interviews/123/pdf", AuthType.TenantToken)]
        [TestCase(UserRoles.Administrator, "/Diagnostics/InterviewPackages", "Cookie")]
        [TestCase(UserRoles.Administrator, "/api/ControlPanelApi/InterviewPackages", "Cookie")]
        public async Task when_requesting_workspace_endpoint_in_administration_should_return_404(
            UserRoles? role, string path, string authenticationType)
        {
            var context = CreateHttpContext(path,
                currentWorkspace: WorkspaceConstants.WorkspaceNames.AdminWorkspaceName,
                authenticationType: authenticationType, role: role);
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
                new EndpointMetadataCollection(new AllowAnonymousAttribute()), null));
            var middleware = CreateCompatibilityMiddleware(_ =>
                throw new AssertionException("The endpoint must not execute."));

            await middleware.Invoke(context);

            context.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
            context.Response.Headers.Should().NotContainKey(HeaderNames.Location);
        }

        [Test]
        public async Task when_user_requests_administration_root_should_redirect_to_workspaces(
            [Values("", "/")] string path,
            [Values("", "/hq")] string applicationPathBase,
            [Values(null, UserRoles.Administrator, UserRoles.Headquarter, UserRoles.Supervisor)] UserRoles? role)
        {
            var context = CreateHttpContext(path,
                currentWorkspace: WorkspaceConstants.WorkspaceNames.AdminWorkspaceName,
                authenticationType: role.HasValue ? "Cookie" : null, role: role,
                applicationPathBase: applicationPathBase);
            var middleware = CreateCompatibilityMiddleware(_ =>
                throw new AssertionException("The home page must not execute."));

            await middleware.Invoke(context);

            context.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
            context.Response.Headers[HeaderNames.Location].ToString().Should().Be(
                $"{applicationPathBase}/administration/Workspaces");
        }

        [TestCase(typeof(WorkspacesController), "Index", UserRoles.Headquarter)]
        [TestCase(typeof(WorkspacesPublicApiController), "Index", UserRoles.Headquarter)]
        [TestCase(typeof(AdministrationController), "Diagnostics", UserRoles.Administrator)]
        [TestCase(typeof(DiagnosticsController), "AuditLog", UserRoles.Administrator)]
        [TestCase(typeof(DiagnosticsController), "TabletInfos", UserRoles.Administrator)]
        [TestCase(typeof(AdminSettingsController), "GetSystemLog", UserRoles.Administrator)]
        [TestCase(typeof(ControlPanelApiController), "TabletInfos", UserRoles.Administrator)]
        [TestCase(typeof(ControlPanelApiController), "Download", UserRoles.Administrator)]
        [TestCase(typeof(ControlPanelApiController), "GetHealthResult", UserRoles.Administrator)]
        [TestCase(typeof(ControlPanelApiController), "GetMetricsState", UserRoles.Administrator)]
        [TestCase(typeof(ControlPanelApiController), "GetServerResponseByStatusCode", UserRoles.Administrator)]
        public async Task when_requesting_administration_endpoint_should_continue_to_authorization(
            Type controller, string action, UserRoles role)
        {
            var context = CreateHttpContext("/" + action,
                currentWorkspace: WorkspaceConstants.WorkspaceNames.AdminWorkspaceName,
                authenticationType: "Cookie", role: role);
            var method = controller.GetMethods().First(m => m.Name == action);
            var metadata = controller.GetCustomAttributes(true).Concat(method.GetCustomAttributes(true)).ToArray();
            metadata.Should().Contain(m => m is AllowAdministrationWorkspaceAttribute);
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), null));
            var nextCalled = false;
            var middleware = CreateCompatibilityMiddleware(_ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            });

            await middleware.Invoke(context);

            nextCalled.Should().BeTrue();
            context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
            context.Response.Headers.Should().NotContainKey(HeaderNames.Location);
        }

        [TestCase(typeof(ReportDataApiController), "HeadquarterSurveysAndStatusesReport")]
        [TestCase(typeof(DiagnosticsController), "InterviewPackages")]
        [TestCase(typeof(ControlPanelApiController), "InterviewPackages")]
        public void workspace_specific_actions_should_not_be_marked_for_administration(Type controller, string action)
        {
            var methods = controller.GetMethods().Where(m => m.Name == action).ToArray();
            methods.Should().NotBeEmpty();
            controller.GetCustomAttributes(true).Should().NotContain(a => a is AllowAdministrationWorkspaceAttribute);
            foreach (var method in methods)
                method.GetCustomAttributes(true).Should().NotContain(a => a is AllowAdministrationWorkspaceAttribute);
        }

        [Test]
        public void both_tablet_info_actions_should_be_marked_for_administration()
        {
            var methods = typeof(DiagnosticsController).GetMethods().Where(m => m.Name == "TabletInfos").ToArray();
            methods.Should().HaveCount(2);
            foreach (var method in methods)
                method.GetCustomAttributes(true).Should().Contain(a => a is AllowAdministrationWorkspaceAttribute);
        }

        [TestCase("/api/ReportDataApi/HeadquarterSurveysAndStatusesReport", UserRoles.Administrator, StatusCodes.Status404NotFound)]
        [TestCase("/Workspaces", UserRoles.Headquarter, StatusCodes.Status204NoContent)]
        [TestCase("/Workspaces", UserRoles.Supervisor, StatusCodes.Status302Found)]
        [TestCase("/Diagnostics/AuditLog", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/api/AdminSettings/GetSystemLog", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/Download", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/Download/Supervisor", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/DownloadApi/GetLatestVersion", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/DownloadApi/GetLatestExtendedVersion", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/DownloadApi/GetLatestSupervisor", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/signalrdiag", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/signalrdiag", UserRoles.Headquarter, StatusCodes.Status403Forbidden)]
        [TestCase("/signalrdiag/negotiate", UserRoles.Administrator, StatusCodes.Status204NoContent)]
        [TestCase("/signalrdiag/negotiate", UserRoles.Headquarter, StatusCodes.Status403Forbidden)]
        public async Task administration_uses_routed_endpoint_metadata_and_existing_authorization(
            string path, UserRoles role, int expectedStatus)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddRouting();
            services.AddSingleton<DiagnosticListener>(new DiagnosticListener("test"));
            services.AddSingleton<DiagnosticSource>(s => s.GetRequiredService<DiagnosticListener>());
            services.AddSingleton(Mock.Of<IWebHostEnvironment>());
            services.AddSingleton(Mock.Of<IHostApplicationLifetime>());
            services.AddControllersWithViews().AddApplicationPart(typeof(WorkspacesController).Assembly);
            services.AddSignalR();
            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
            services.AddAuthorization();
            services.AddSingleton(Mock.Of<IWorkspaceContextAccessor>(x =>
                x.CurrentWorkspace() == new WorkspaceContext(WorkspaceConstants.WorkspaceNames.AdminWorkspaceName, "", null)));
            using var provider = services.BuildServiceProvider();
            var app = new ApplicationBuilder(provider);
            app.UseRouting();
            app.Use(async (HttpContext context, RequestDelegate next) =>
            {
                context.GetEndpoint().Should().NotBeNull();
                await next(context);
            });
            app.Use(next => CreateCompatibilityMiddleware(next).Invoke);
            app.Use(next => CreateMiddleware(next).Invoke);
            app.UseAuthorization();
            app.Use((HttpContext context, RequestDelegate next) =>
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return Task.CompletedTask;
            });
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
                endpoints.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
                endpoints.MapHub<SignalrDiagnosticHub>("/signalrdiag");
            });
            var context = new DefaultHttpContext
            {
                RequestServices = provider,
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim(ClaimTypes.Role, role.ToString()) }, "Cookie"))
            };
            context.Request.PathBase = "/administration";
            context.Request.Path = path;
            context.Request.Method = path.EndsWith("/negotiate") ? "POST" : "GET";

            await app.Build()(context);

            context.Response.StatusCode.Should().Be(expectedStatus);
        }

        [TestCase("primary")]
        [TestCase("users")]
        public async Task when_non_admin_requests_other_workspace_root_should_continue(string workspace)
        {
            var context = CreateHttpContext("/", currentWorkspace: workspace,
                authenticationType: "Cookie", role: UserRoles.Headquarter);
            var nextCalled = false;
            var middleware = CreateMiddleware(_ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            });

            await middleware.Invoke(context);

            nextCalled.Should().BeTrue();
            context.Response.Headers.Should().NotContainKey(HeaderNames.Location);
        }

        [Test]
        public async Task when_reexecuting_denied_administration_request_should_render_error_page()
        {
            var context = CreateHttpContext("/Reports",
                currentWorkspace: WorkspaceConstants.WorkspaceNames.AdminWorkspaceName,
                authenticationType: "Cookie", role: UserRoles.Headquarter);
            using var body = new MemoryStream();
            context.Response.Body = body;
            using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            var app = new ApplicationBuilder(services);
            app.UseStatusCodePagesWithReExecute("/error/{0}");
            app.Use(next => CreateCompatibilityMiddleware(next).Invoke);
            app.Run(async httpContext =>
            {
                httpContext.Request.Path.Value.Should().Be("/error/404");
                httpContext.Response.ContentType = "text/html";
                await httpContext.Response.WriteAsync("Not found");
            });

            await app.Build()(context);

            Encoding.UTF8.GetString(body.ToArray()).Should().Be("Not found");
            context.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
            context.Response.Headers.Should().NotContainKey(HeaderNames.Location);
        }

        [Test]
        public async Task when_tenant_token_requests_incompatible_administration_endpoint_should_not_authenticate()
        {
            var exportServiceSettings = new Mock<IPlainKeyValueStorage<ExportServiceSettings>>();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddRouting();
            services.AddSingleton<DiagnosticListener>(new DiagnosticListener("test"));
            services.AddSingleton<DiagnosticSource>(s => s.GetRequiredService<DiagnosticListener>());
            services.AddAuthentication(AuthType.TenantToken)
                .AddScheme<AuthenticationSchemeOptions, TenantTokenAuthenticationHandler>(
                    AuthType.TenantToken, _ => { });
            services.AddSingleton(exportServiceSettings.Object);
            services.AddSingleton(Mock.Of<IWorkspaceContextAccessor>(x =>
                x.CurrentWorkspace() == new WorkspaceContext(
                    WorkspaceConstants.WorkspaceNames.AdminWorkspaceName, "", null)));
            using var provider = services.BuildServiceProvider();
            var app = new ApplicationBuilder(provider);
            app.UseRouting();
            app.UseAdministrationWorkspaceCompatibility();
            app.UseAuthentication();
            app.UseEndpoints(endpoints =>
                endpoints.MapGet("/api/v1/interviews/{id}/pdf", () => Results.Ok()));

            var context = new DefaultHttpContext
            {
                RequestServices = provider
            };
            context.Request.PathBase = "/administration";
            context.Request.Path = "/api/v1/interviews/123/pdf";
            context.Request.Headers[HeaderNames.Authorization] = "TenantToken invalid";

            await app.Build()(context);

            context.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
            exportServiceSettings.Verify(
                storage => storage.GetById(AppSetting.ExportServiceStorageKey), Times.Never);
        }

        [Test]
        public async Task when_tenant_token_requests_incompatible_administration_page_should_render_404_without_authentication()
        {
            var exportServiceSettings = new Mock<IPlainKeyValueStorage<ExportServiceSettings>>();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddRouting();
            services.AddSingleton<DiagnosticListener>(new DiagnosticListener("test"));
            services.AddSingleton<DiagnosticSource>(s => s.GetRequiredService<DiagnosticListener>());
            services.AddAuthentication(AuthType.TenantToken)
                .AddScheme<AuthenticationSchemeOptions, TenantTokenAuthenticationHandler>(
                    AuthType.TenantToken, _ => { });
            services.AddAuthorization();
            services.AddSingleton(exportServiceSettings.Object);
            services.AddSingleton(Mock.Of<IWorkspaceContextAccessor>(x =>
                x.CurrentWorkspace() == new WorkspaceContext(
                    WorkspaceConstants.WorkspaceNames.AdminWorkspaceName, "", null)));
            using var provider = services.BuildServiceProvider();
            var app = new ApplicationBuilder(provider);
            app.UseStatusCodePagesWithReExecute("/error/{0}");
            app.UseRouting();
            app.UseAdministrationWorkspaceCompatibility();
            app.UseWorkspaceAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapGet("/Reports", () => Results.Ok());
                endpoints.MapGet("/Workspaces", () => Results.Ok())
                    .WithMetadata(new AllowAdministrationWorkspaceAttribute());
                endpoints.MapGet("/error/404", async context =>
                {
                    context.Response.ContentType = "text/html";
                    await context.Response.WriteAsync("Not found");
                }).WithMetadata(new AllowAdministrationWorkspaceAttribute());
            });

            using var body = new MemoryStream();
            var context = new DefaultHttpContext { RequestServices = provider };
            context.Response.Body = body;
            context.Request.PathBase = "/administration";
            context.Request.Path = "/Reports";
            context.Request.Method = "GET";
            context.Request.Headers[HeaderNames.Authorization] = "TenantToken invalid";

            await app.Build()(context);

            context.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
            context.Response.ContentType.Should().Be("text/html");
            Encoding.UTF8.GetString(body.ToArray()).Should().Be("Not found");
            exportServiceSettings.Verify(
                storage => storage.GetById(AppSetting.ExportServiceStorageKey), Times.Never);

            foreach (var path in new[] { "/error/404", "/Workspaces" })
            {
                var allowedContext = new DefaultHttpContext { RequestServices = provider };
                allowedContext.Request.PathBase = "/administration";
                allowedContext.Request.Path = path;
                allowedContext.Request.Method = "GET";
                allowedContext.Request.Headers[HeaderNames.Authorization] = "TenantToken invalid";

                Func<Task> execute = () => app.Build()(allowedContext);
                await execute.Should().ThrowAsync<System.Configuration.ConfigurationErrorsException>();
            }
            exportServiceSettings.Verify(
                storage => storage.GetById(AppSetting.ExportServiceStorageKey), Times.Exactly(2));
        }

        class EndpointFeature : IEndpointFeature
        {
            public Endpoint Endpoint { get; set; }
        }

        private HttpContext CreateHttpContext(string requestPath = "/",
            string[] userClaimWorkspaces = null,
            string[] serverWorkspaces = null,
            string[] disabledWorkspaces = null,
            string currentWorkspace = null,
            string authenticationType = null,
            UserRoles? role = null,
            string applicationPathBase = "",
            params (string name, string value)[] cookies)
        {
            serverWorkspaces ??= userClaimWorkspaces;
            var workspacesCache = Create.Service.WorkspacesCache(serverWorkspaces, disabledWorkspaces);

            var result = new DefaultHttpContext();
            result.Request.Path = requestPath;
            result.Request.PathBase = currentWorkspace == null
                ? applicationPathBase
                : $"{applicationPathBase}/{currentWorkspace}";

            if (cookies != null)
            {
                result.Request.Headers["Cookie"] = cookies.Select(c => $"{c.name}={c.value}").ToArray();
            }

            var workspaces = userClaimWorkspaces ?? new[] { WorkspaceConstants.DefaultWorkspaceName };

            var claims = workspaces.Select(x => new Claim(WorkspaceConstants.ClaimType, x)).ToList();
            if (role.HasValue)
                claims.Add(new Claim(ClaimTypes.Role, role.Value.ToString()));
            result.User = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType));

            var authorizedUser = new AuthorizedUser(Mock.Of<IHttpContextAccessor>(x => x.HttpContext == result), workspacesCache);

            var workspacesAccessor = Mock.Of<IWorkspaceContextAccessor>(x => x.CurrentWorkspace() ==
                                                                             (currentWorkspace == null
                                                                                 ? null
                                                                                 : new WorkspaceContext(
                                                                                     currentWorkspace, String.Empty, null)
                                                                                  {
                                                                                     PathBase = applicationPathBase
                                                                                  }));

            result.RequestServices = Mock.Of<IServiceProvider>(
                x => x.GetService(typeof(IWorkspaceContextAccessor)) == workspacesAccessor
                     && x.GetService(typeof(IAuthorizedUser)) == authorizedUser
                     && x.GetService(typeof(IWorkspacesCache)) == workspacesCache
            );

            return result;
        }

        private WorkspaceRedirectMiddleware CreateMiddleware(
            RequestDelegate next = null)
        {
            RequestDelegate testNext = next;
            if (testNext == null)
            {
                testNext = innerHttpContext => Task.CompletedTask;
            }

            var middleware = new WorkspaceRedirectMiddleware(
                testNext,
                new MockDataProtectorProvider()
            );

            return middleware;
        }

        private AdministrationWorkspaceCompatibilityMiddleware CreateCompatibilityMiddleware(
            RequestDelegate next = null)
        {
            RequestDelegate testNext = next ?? (_ => Task.CompletedTask);
            return new AdministrationWorkspaceCompatibilityMiddleware(testNext);
        }
    }
}
