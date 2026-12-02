using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using WB.UI.Headquarters.Code.Workspaces;

namespace WB.UI.Headquarters.Controllers
{
    [Authorize(Roles = "Administrator")]
    [AllowAdministrationWorkspace]
    public class SignalrDiagnosticHub : Hub
    {
        public Task Ping()
        {
            HttpTransportType transportType = Context.Features.Get<IHttpTransportFeature>().TransportType;
            return Clients.Caller.SendAsync("Pong", transportType.ToString());
        }
    }
}
