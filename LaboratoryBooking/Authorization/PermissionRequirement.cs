using System.Security.Claims;
using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Authorization;

namespace LaboratoryBooking.Authorization;

public static class AuthorizationPolicies
{
    public const string ViewCertificatesOrOwn = "ViewCertificatesOrOwn";
}

public sealed class PermissionRequirement(params Permission[] permissions) : IAuthorizationRequirement
{
    public IReadOnlyList<Permission> Permissions { get; } = permissions;
}

public sealed class PermissionAuthorizationHandler(RbacPolicyService rbac)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        var roleValue = context.User.FindFirst(ClaimTypes.Role)?.Value;
        if (Enum.TryParse<UserRole>(roleValue, ignoreCase: false, out var role)
            && Enum.IsDefined(role)
            && requirement.Permissions.Any(permission => rbac.IsAllowed(role, permission)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
