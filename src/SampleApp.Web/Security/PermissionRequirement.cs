using Microsoft.AspNetCore.Authorization;
using SampleApp.Core.Security;

namespace SampleApp.Web.Security;

public sealed class PermissionRequirement : IAuthorizationRequirement
{
    public PermissionRequirement(Permission permission)
    {
        Permission = permission;
    }

    public Permission Permission { get; }
}
