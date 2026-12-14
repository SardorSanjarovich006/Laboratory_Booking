using System.Security.Claims;
using LaboratoryBooking.Models;

namespace LaboratoryBooking.Authorization;

public sealed record AuthenticatedUser(string Id, UserRole Role);

public static class AuthenticatedPrincipalExtensions
{
    public static AuthenticatedUser GetAuthenticatedUser(this ClaimsPrincipal principal)
    {
        var userId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var roleValue = principal.FindFirst(ClaimTypes.Role)?.Value;
        if (string.IsNullOrWhiteSpace(userId)
            || !Enum.TryParse<UserRole>(roleValue, ignoreCase: false, out var role)
            || !Enum.IsDefined(role))
        {
            throw new InvalidOperationException("Authenticated principal is missing required user claims.");
        }

        return new AuthenticatedUser(userId, role);
    }
}
