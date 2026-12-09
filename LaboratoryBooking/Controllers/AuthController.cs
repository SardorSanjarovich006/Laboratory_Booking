using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly InMemoryStore _store;
    private readonly GoogleOAuthStateService _oauthState;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;

    public AuthController(
        InMemoryStore store,
        GoogleOAuthStateService oauthState,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory)
    {
        _store = store;
        _oauthState = oauthState;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
    }

    [HttpPost("register")]
    public IActionResult Register([FromBody] RegisterRequest request)
    {
        if (request.Role != UserRole.Student)
        {
            return StatusCode(403, new { message = "Ro‘yxatdan faqat talaba sifatida o‘tish mumkin." });
        }

        if (string.IsNullOrWhiteSpace(request.Username)
            || string.IsNullOrWhiteSpace(request.Password)
            || string.IsNullOrWhiteSpace(request.FullName))
        {
            return BadRequest(new { message = "Login, parol va ism-familiyani kiriting." });
        }

        if (request.Username.Trim().Length < 3)
        {
            return BadRequest(new { message = "Login kamida 3 ta belgidan iborat bo‘lishi kerak." });
        }

        if (request.Password.Length < 8)
        {
            return BadRequest(new { message = "Parol kamida 8 ta belgidan iborat bo‘lishi kerak." });
        }

        User? created = null;
        var response = _store.WriteAuth(() =>
        {
            var username = request.Username.Trim();
            if (_store.Users.Values.Any(x => x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
            {
                return (Conflict: true, Message: "Bu login band.");
            }

            created = new User
            {
                Id = $"student-{Guid.NewGuid():N}",
                Username = username,
                FullName = request.FullName.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12),
                Role = UserRole.Student
            };

            _store.Users[created.Id] = created;
            _store.Certificates[created.Id] = new SafetyCertificate
            {
                StudentId = created.Id,
                SafetyInstructionCompleted = false,
                IssuedAt = null,
                ExpiresAt = null,
                IsActive = false
            };

            return (Conflict: false, Message: "Ro‘yxatdan o‘tish muvaffaqiyatli.");
        });

        if (response.Conflict)
        {
            return Conflict(new { message = response.Message });
        }

        return Ok(new
        {
            message = response.Message,
            user = new
            {
                created!.Id,
                created.Username,
                created.FullName,
                Role = created.Role.ToString()
            }
        });
    }

    [HttpPost("login")]
    public IActionResult Login([FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Login va parolni kiriting." });
        }

        var user = _store.Read(() => _store.Users.Values.FirstOrDefault(x =>
            x.Username.Equals(request.Username.Trim(), StringComparison.OrdinalIgnoreCase)));

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return Unauthorized(new { message = "Login yoki parol noto‘g‘ri." });
        }

        return Ok(new
        {
            message = "Tizimga kirildi.",
            user = new
            {
                user.Id,
                user.Username,
                user.FullName,
                Role = user.Role.ToString()
            }
        });
    }

    [HttpGet("google")]
    public IActionResult GoogleLogin()
    {
        var clientId = _configuration["GoogleOAuth:ClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return StatusCode(503, new
            {
                message = "Google OAuth sozlanmagan. GoogleOAuth__ClientId va GoogleOAuth__ClientSecret muhit o‘zgaruvchilarini bering."
            });
        }

        var pending = _oauthState.Create();
        var callback = new UriBuilder(
            Request.Scheme,
            Request.Host.Host,
            Request.Host.Port ?? (Request.Scheme == "https" ? 443 : 80),
            "/api/auth/google/callback")
        {
            Scheme = Request.Scheme
        }.Uri.ToString();

        var query = new Dictionary<string, string?>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = callback,
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["state"] = pending.State,
            ["nonce"] = pending.Nonce,
            ["code_challenge"] = pending.CodeChallenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account"
        };

        var authorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth?"
            + string.Join("&", query.Select(x =>
                $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value ?? "")}"));
        return Redirect(authorizeUrl);
    }

    [HttpGet("google/callback")]
    public async Task<IActionResult> GoogleCallback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Redirect("/?oauth_error=" + Uri.EscapeDataString(error));
        }

        if (string.IsNullOrWhiteSpace(code)
            || string.IsNullOrWhiteSpace(state)
            || !_oauthState.TryConsume(state, out var pending)
            || pending is null)
        {
            return Redirect("/?oauth_error=invalid_state");
        }

        var clientId = _configuration["GoogleOAuth:ClientId"];
        var clientSecret = _configuration["GoogleOAuth:ClientSecret"];
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return Redirect("/?oauth_error=configuration");
        }

        var callback = new UriBuilder(
            Request.Scheme,
            Request.Host.Host,
            Request.Host.Port ?? (Request.Scheme == "https" ? 443 : 80),
            "/api/auth/google/callback").Uri.ToString();

        var httpClient = _httpClientFactory.CreateClient();
        using var tokenResponse = await httpClient.PostAsync(
            "https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["code"] = code,
                ["code_verifier"] = pending.CodeVerifier,
                ["grant_type"] = "authorization_code",
                ["redirect_uri"] = callback
            }),
            cancellationToken);

        if (!tokenResponse.IsSuccessStatusCode)
        {
            return Redirect("/?oauth_error=token_exchange");
        }

        await using var tokenStream = await tokenResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var tokenJson = await JsonDocument.ParseAsync(tokenStream, cancellationToken: cancellationToken);
        if (!tokenJson.RootElement.TryGetProperty("id_token", out var idTokenElement))
        {
            return Redirect("/?oauth_error=no_id_token");
        }

        var idToken = idTokenElement.GetString();
        if (string.IsNullOrWhiteSpace(idToken))
        {
            return Redirect("/?oauth_error=no_id_token");
        }

        try
        {
            const string metadataAddress = "https://accounts.google.com/.well-known/openid-configuration";
            var configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                metadataAddress,
                new OpenIdConnectConfigurationRetriever());
            var configuration = await configurationManager.GetConfigurationAsync(cancellationToken);

            var validationParameters = new TokenValidationParameters
            {
                ValidIssuer = "https://accounts.google.com",
                ValidAudience = clientId,
                IssuerSigningKeys = configuration.SigningKeys,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(1),
                RequireSignedTokens = true
            };

            var handler = new JwtSecurityTokenHandler();
            var principal = handler.ValidateToken(idToken, validationParameters, out _);
            var nonce = principal.FindFirst("nonce")?.Value;
            if (!string.Equals(nonce, pending.Nonce, StringComparison.Ordinal))
            {
                return Redirect("/?oauth_error=invalid_nonce");
            }

            var subject = principal.FindFirst("sub")?.Value;
            var email = principal.FindFirst("email")?.Value;
            var emailVerified = principal.FindFirst("email_verified")?.Value;
            var name = principal.FindFirst("name")?.Value;
            if (string.IsNullOrWhiteSpace(subject)
                || !string.Equals(emailVerified, "true", StringComparison.OrdinalIgnoreCase))
            {
                return Redirect("/?oauth_error=unverified_identity");
            }

            User? user = null;
            _store.Write(() =>
            {
                user = _store.Users.Values.FirstOrDefault(x =>
                    x.Username.Equals($"google:{subject}", StringComparison.OrdinalIgnoreCase));

                if (user is null)
                {
                    user = new User
                    {
                        Id = $"student-google-{subject}",
                        Username = $"google:{subject}",
                        FullName = !string.IsNullOrWhiteSpace(name)
                            ? name
                            : (email ?? "Google foydalanuvchisi"),
                        PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), workFactor: 12),
                        Role = UserRole.Student
                    };
                    _store.Users[user.Id] = user;
                    _store.Certificates[user.Id] = new SafetyCertificate
                    {
                        StudentId = user.Id,
                        SafetyInstructionCompleted = false,
                        IsActive = false
                    };
                }
            });

            Response.Cookies.Append("LabReserve.Session", user!.Id, new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                MaxAge = TimeSpan.FromHours(8)
            });
            return Redirect("/?oauth=success");
        }
        catch (SecurityTokenException)
        {
            return Redirect("/?oauth_error=invalid_id_token");
        }
        catch (Exception)
        {
            return Redirect("/?oauth_error=oidc_validation");
        }
    }

    [HttpGet("me")]
    public IActionResult Me()
    {
        if (!Request.Cookies.TryGetValue("LabReserve.Session", out var userId))
        {
            return Unauthorized(new { message = "Tizimga kirilmagan." });
        }

        var user = _store.Read(() => _store.Users.TryGetValue(userId, out var found) ? found : null);
        if (user is null)
        {
            return Unauthorized(new { message = "Sessiya topilmadi." });
        }

        return Ok(new
        {
            user = new
            {
                user.Id,
                user.Username,
                user.FullName,
                Role = user.Role.ToString()
            }
        });
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        Response.Cookies.Delete("LabReserve.Session");
        return Ok(new { message = "Tizimdan chiqildi." });
    }
}
