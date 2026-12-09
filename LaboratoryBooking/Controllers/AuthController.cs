using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using OtpNet;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly InMemoryStore _store;
    private readonly GoogleOAuthStateService _oauthState;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SecurityProtectionService _security;
    private readonly SessionService _sessions;

    public AuthController(
        InMemoryStore store,
        GoogleOAuthStateService oauthState,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        SecurityProtectionService security,
        SessionService sessions)
    {
        _store = store;
        _oauthState = oauthState;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _security = security;
        _sessions = sessions;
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
    public IActionResult Login([FromBody] LoginRequest request, [FromQuery] string? totpCode)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Login va parolni kiriting." });
        }

        var failureKey = $"{HttpContext.Connection.RemoteIpAddress}:{request.Username.Trim()}";
        if (_security.IsLocked(failureKey))
        {
            var remaining = _security.RemainingLock(failureKey);
            Response.Headers.RetryAfter = $"{Math.Ceiling(remaining.TotalSeconds)}";
            return StatusCode(429, new
            {
                message = "Ko‘p muvaffaqiyatsiz urinishlar. 15 daqiqadan keyin qayta urinib ko‘ring.",
                retryAfterSeconds = Math.Ceiling(remaining.TotalSeconds)
            });
        }

        var user = _store.Read(() => _store.Users.Values.FirstOrDefault(x =>
            x.Username.Equals(request.Username.Trim(), StringComparison.OrdinalIgnoreCase)));

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            _security.RegisterFailure(failureKey);
            return Unauthorized(new { message = "Login yoki parol noto‘g‘ri." });
        }

        if (user.IsTotpEnabled)
        {
            if (string.IsNullOrWhiteSpace(totpCode))
            {
                return StatusCode(401, new
                {
                    mfaRequired = true,
                    message = "TOTP 2FA kodini kiriting."
                });
            }

            var totp = new Totp(Base32Encoding.ToBytes(user.TotpSecret!));
            if (!totp.VerifyTotp(totpCode, out _, new VerificationWindow(previous: 1, future: 1)))
            {
                _security.RegisterFailure(failureKey);
                return Unauthorized(new
                {
                    mfaRequired = true,
                    message = "TOTP kod noto‘g‘ri."
                });
            }
        }

        _security.ResetFailures(failureKey);
        Request.Cookies.TryGetValue("LabReserve.Session", out var oldSessionId);
        _sessions.TryRotate(oldSessionId, user.Id, out var session);
        Response.Cookies.Append("LabReserve.Session", session.Id, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,
            Expires = session.ExpiresAt
        });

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

    [HttpPost("2fa/setup")]
    public IActionResult SetupTotp()
    {
        var user = GetCookieUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Avval tizimga kiring." });
        }

        var secretBytes = KeyGeneration.GenerateRandomKey(20);
        var secret = Base32Encoding.ToString(secretBytes);
        user.TotpSecret = secret;
        user.IsTotpEnabled = false;

        var issuer = Uri.EscapeDataString("LabReserve");
        var account = Uri.EscapeDataString(user.Username);
        var otpauthUri = $"otpauth://totp/{issuer}:{account}?secret={secret}&issuer={issuer}&digits=6&period=30";
        return Ok(new
        {
            secret,
            otpauthUri,
            message = "Authenticator ilovasida QR yoki kalitni qo‘shing, so‘ng kodni tasdiqlang."
        });
    }

    [HttpPost("2fa/verify")]
    public IActionResult VerifyTotp([FromBody] TotpVerifyRequest request)
    {
        var user = GetCookieUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Avval tizimga kiring." });
        }

        if (string.IsNullOrWhiteSpace(user.TotpSecret))
        {
            return BadRequest(new { message = "Avval 2FA sozlamasini boshlang." });
        }

        var totp = new Totp(Base32Encoding.ToBytes(user.TotpSecret));
        if (!totp.VerifyTotp(request.Code, out _, new VerificationWindow(previous: 1, future: 1)))
        {
            return Unauthorized(new { message = "TOTP kod noto‘g‘ri." });
        }

        user.IsTotpEnabled = true;
        return Ok(new { message = "TOTP 2FA yoqildi.", enabled = true });
    }

    [HttpPost("2fa/disable")]
    public IActionResult DisableTotp([FromBody] TotpVerifyRequest request)
    {
        var user = GetCookieUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Avval tizimga kiring." });
        }

        if (!user.IsTotpEnabled || string.IsNullOrWhiteSpace(user.TotpSecret))
        {
            return Ok(new { message = "TOTP 2FA yoqilmagan.", enabled = false });
        }

        var totp = new Totp(Base32Encoding.ToBytes(user.TotpSecret));
        if (!totp.VerifyTotp(request.Code, out _, new VerificationWindow(previous: 1, future: 1)))
        {
            return Unauthorized(new { message = "TOTP kod noto‘g‘ri." });
        }

        user.IsTotpEnabled = false;
        user.TotpSecret = null;
        return Ok(new { message = "TOTP 2FA o‘chirildi.", enabled = false });
    }

    [HttpPost("password/reset-request")]
    public IActionResult PasswordResetRequest([FromBody] PasswordResetRequest request)
    {
        var user = _store.Read(() => _store.Users.Values.FirstOrDefault(x =>
            x.Username.Equals(request.Username?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)));

        if (user is not null)
        {
            var reset = _security.CreateResetToken(user.Id);
            if (_configuration["DemoPasswordReset"] != "false")
            {
                return Ok(new
                {
                    message = "Demo uchun tiklash tokeni yaratildi.",
                    resetToken = reset.Token,
                    expiresAt = reset.ExpiresAt
                });
            }
        }

        return Ok(new
        {
            message = "Agar hisob mavjud bo‘lsa, parolni tiklash yo‘riqnomasi yuboriladi."
        });
    }

    [HttpPost("password/reset-confirm")]
    public IActionResult PasswordResetConfirm([FromBody] PasswordResetConfirmRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token)
            || string.IsNullOrWhiteSpace(request.NewPassword)
            || request.NewPassword.Length < 8)
        {
            return BadRequest(new { message = "Token va kamida 8 belgili yangi parol talab qilinadi." });
        }

        if (!_security.TryConsumeResetToken(request.Token, out var reset) || reset is null)
        {
            return BadRequest(new { message = "Tiklash tokeni noto‘g‘ri yoki muddati tugagan." });
        }

        var user = _store.Read(() => _store.Users.TryGetValue(reset.UserId, out var found) ? found : null);
        if (user is null)
        {
            return BadRequest(new { message = "Foydalanuvchi topilmadi." });
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword, workFactor: 12);
        user.IsTotpEnabled = false;
        user.TotpSecret = null;
        return Ok(new { message = "Parol muvaffaqiyatli tiklandi. TOTP 2FA qayta sozlanishi kerak." });
    }

    private User? GetCookieUser()
    {
        if (!Request.Cookies.TryGetValue("LabReserve.Session", out var sessionId)
            || !_sessions.TryGet(sessionId, out var session)
            || session is null)
        {
            return null;
        }
        return _store.Read(() => _store.Users.TryGetValue(session.UserId, out var found) ? found : null);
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

            Request.Cookies.TryGetValue("LabReserve.Session", out var oldSessionId);
            _sessions.TryRotate(oldSessionId, user!.Id, out var session);
            Response.Cookies.Append("LabReserve.Session", session.Id, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                IsEssential = true,
                Expires = session.ExpiresAt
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
        if (!Request.Cookies.TryGetValue("LabReserve.Session", out var sessionId)
            || !_sessions.TryGet(sessionId, out var session)
            || session is null)
        {
            return Unauthorized(new { message = "Tizimga kirilmagan." });
        }

        var user = _store.Read(() => _store.Users.TryGetValue(session.UserId, out var found) ? found : null);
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
        if (Request.Cookies.TryGetValue("LabReserve.Session", out var sessionId))
        {
            _sessions.Revoke(sessionId);
        }

        Response.Cookies.Delete("LabReserve.Session", new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            IsEssential = true
        });
        return Ok(new { message = "Tizimdan chiqildi." });
    }
}
