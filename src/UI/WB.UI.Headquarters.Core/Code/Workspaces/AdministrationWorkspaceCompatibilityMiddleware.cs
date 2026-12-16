#nullable enable
using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using WB.Infrastructure.Native.Workspaces;

namespace WB.UI.Headquarters.Code.Workspaces
{
    public class AdministrationWorkspaceCompatibilityMiddleware
    {
        private readonly RequestDelegate next;

        public AdministrationWorkspaceCompatibilityMiddleware(RequestDelegate next)
        {
            this.next = next ?? throw new ArgumentNullException(nameof(next));
        }

        public async Task Invoke(HttpContext context)
        {
            var currentWorkspace = context.RequestServices.GetRequiredService<IWorkspaceContextAccessor>()
                .CurrentWorkspace();

            if (currentWorkspace == null || !currentWorkspace.IsAdministrationWorkspace()
                || context.Features.Get<IStatusCodeReExecuteFeature>() != null)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            if (!context.Request.Path.HasValue || context.Request.Path == "/")
            {
                context.Response.Redirect($"{context.Request.PathBase}/Workspaces");
                return;
            }

            if (context.GetEndpoint()?.Metadata.GetMetadata<AllowAdministrationWorkspaceAttribute>() == null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context).ConfigureAwait(false);
        }
    }
}
