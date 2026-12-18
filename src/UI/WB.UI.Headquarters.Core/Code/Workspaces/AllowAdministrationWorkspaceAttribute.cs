using System;

namespace WB.UI.Headquarters.Code.Workspaces
{
    // Marks endpoints that can run against the administration schema; authorization still applies.
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class AllowAdministrationWorkspaceAttribute : Attribute
    {
    }
}
