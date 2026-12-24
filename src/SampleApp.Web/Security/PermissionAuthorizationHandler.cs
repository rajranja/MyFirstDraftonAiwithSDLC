using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using SampleApp.Core.Domain;
using SampleApp.Core.Security;

namespace SampleApp.Web.Security;

/// <summary>Succeeds when the signed-in user's role holds the permission, per <see cref="RolePermissions"/>.</summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var roleClaim = context.User.FindFirstValue(ClaimTypes.Role);
        if (Enum.TryParse<UserRole>(roleClaim, ignoreCase: false, out var role)
            && Enum.IsDefined(role)
            && RolePermissions.Can(role, requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
