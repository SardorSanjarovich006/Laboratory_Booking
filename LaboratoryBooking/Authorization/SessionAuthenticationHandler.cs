using System.Security.Claims;
using System.Text.Encodings.Web;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LaboratoryBooking.Authorization;

public sealed class SessionAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private const string SessionCookieName = "LabReserve.Session";
    private readonly InMemoryStore _store;
    private readonly SessionService _sessions;
    private readonly SecurityAuditService _audit;

    public SessionAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        InMemoryStore store,
        SessionService sessions,
        SecurityAuditService audit)
        : base(options, logger, encoder)
    {
        _store = store;
        _sessions = sessions;
        _audit = audit;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(SessionCookieName, out var token))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!_sessions.TryGet(token, out var session) || session is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Session is invalid or expired."));
        }

        var user = _store.Read(() =>
            _store.Users.TryGetValue(session.UserId, out var found) ? found : null);
        if (user is null || user.IsBlocked || !Enum.IsDefined(user.Role))
        {
            return Task.FromResult(AuthenticateResult.Fail("Session user is unavailable."));
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim("labreserve:session-id", session.SessionKey.ToString("N"))
        };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        _audit.Record(Context, null, "authorization.authentication", "denied");
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        await Response.WriteAsJsonAsync(new
        {
            message = "Tizimga kirilgan xavfsiz sessiya talab qilinadi."
        });
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        var userId = Context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        _audit.Record(Context, userId, "authorization.policy", "denied");
        Response.StatusCode = StatusCodes.Status403Forbidden;
        await Response.WriteAsJsonAsync(new { message = "Bu amal uchun ruxsat yo‘q." });
    }
}
