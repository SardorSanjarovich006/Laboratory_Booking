using LaboratoryBooking.Models;
using LaboratoryBooking.Authorization;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OtpNet;
using QRCoder;
using System.Net.Mail;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Authorize]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private const string GoogleOAuthStateCookieName = "LabReserve.GoogleOAuth.State";
    private const string GoogleOAuthStateCookiePath = "/api/auth/google";

    private readonly InMemoryStore _store;
    private readonly GoogleOAuthStateService _oauthState;
    private readonly IConfigurationManager<OpenIdConnectConfiguration> _googleConfigurationManager;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SecurityProtectionService _security;
    private readonly SessionService _sessions;
    private readonly SecurityAuditService _audit;
    private readonly OneTimeTokenService _tokens;
    private readonly PasswordPolicyService _passwordPolicy;
    private readonly EmailDeliveryService _emailDelivery;

    public AuthController(
        InMemoryStore store,
        GoogleOAuthStateService oauthState,
        IConfigurationManager<OpenIdConnectConfiguration> googleConfigurationManager,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        SecurityProtectionService security,
        SessionService sessions,
        SecurityAuditService audit,
        OneTimeTokenService tokens,
        PasswordPolicyService passwordPolicy,
        EmailDeliveryService emailDelivery)
    {
        _store = store;
        _oauthState = oauthState;
        _googleConfigurationManager = googleConfigurationManager;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _security = security;
        _sessions = sessions;
        _audit = audit;
        _tokens = tokens;
        _passwordPolicy = passwordPolicy;
        _emailDelivery = emailDelivery;
    }

    private string GoogleCallbackUri() =>
        $"{(_configuration["App:PublicBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/')}/api/auth/google/callback";

    private IActionResult GoogleOAuthDenied(string errorCode, string? auditReason = null)
    {
        _audit.Record(HttpContext, null, "auth.google", "denied", auditReason ?? errorCode);
        return Redirect("/?oauth_error=" + Uri.EscapeDataString(errorCode));
    }

    private static CookieOptions GoogleOAuthStateCookieOptions() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        IsEssential = true,
        Path = GoogleOAuthStateCookiePath
    };

    private static bool FixedTimeStateEquals(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        var leftHash = SHA256.HashData(Encoding.UTF8.GetBytes(left));
        var rightHash = SHA256.HashData(Encoding.UTF8.GetBytes(right));
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }

    private IActionResult LoginLocked(string failureKey)
    {
        var remaining = _security.RemainingLock(failureKey);
        Response.Headers.RetryAfter = $"{Math.Ceiling(remaining.TotalSeconds)}";
        _audit.Record(HttpContext, null, "auth.login", "locked");
        return StatusCode(429, new
        {
            message = "Ko‘p muvaffaqiyatsiz urinishlar. 15 daqiqadan keyin qayta urinib ko‘ring.",
            retryAfterSeconds = Math.Ceiling(remaining.TotalSeconds)
        });
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken cancellationToken)
    {
        if (request.Role != UserRole.Student)
        {
            _audit.Record(HttpContext, null, "account.register", "denied", "attempted privileged role");
            return StatusCode(403, new { message = "Ro‘yxatdan faqat talaba sifatida o‘tish mumkin." });
        }

        if (string.IsNullOrWhiteSpace(request.Username)
            || string.IsNullOrWhiteSpace(request.Password)
            || string.IsNullOrWhiteSpace(request.FullName)
            || string.IsNullOrWhiteSpace(request.Email))
        {
            return BadRequest(new { message = "Login, email, parol va ism-familiyani kiriting." });
        }

        if (request.Username.Trim().Length < 3)
        {
            return BadRequest(new { message = "Login kamida 3 ta belgidan iborat bo‘lishi kerak." });
        }

        // Kirishda '@' bor qiymat email deb qaraladi, shuning uchun login '@' o‘z ichiga olmasligi kerak
        // (aks holda boshqa foydalanuvchining email manzilini login sifatida egallab olish mumkin bo‘lardi).
        if (request.Username.Contains('@'))
        {
            return BadRequest(new { message = "Login ‘@’ belgisini o‘z ichiga olmasligi kerak." });
        }

        var passwordCheck = _passwordPolicy.Validate(request.Password, request.Username, request.Email);
        if (!passwordCheck.Valid)
        {
            return BadRequest(new { message = passwordCheck.Error });
        }

        try
        {
            _ = new MailAddress(request.Email.Trim());
        }
        catch (FormatException)
        {
            return BadRequest(new { message = "Email manzili noto‘g‘ri." });
        }

        User? created = null;
        var response = _store.WriteAuth(() =>
        {
            var username = request.Username.Trim();
            var email = request.Email.Trim();
            if (_store.Users.Values.Any(x =>
                x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)
                || string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase)))
            {
                return (Conflict: true, Message: "Bu login yoki email band.");
            }

            created = new User
            {
                Id = $"student-{Guid.NewGuid():N}",
                Username = username,
                Email = email,
                FullName = request.FullName.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12),
                Role = UserRole.Student
            };

            _store.Users[created.Id] = created;
            _store.SaveUser(created);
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
            _audit.Record(HttpContext, null, "account.register", "denied", "duplicate account identifier");
            return Conflict(new { message = response.Message });
        }

        _audit.Record(HttpContext, created!.Id, "account.register", "success");
        var verificationLink = await CreateAndSendEmailVerificationAsync(created, cancellationToken);

        return Ok(new
        {
            message = verificationLink
                ? "Ro‘yxatdan o‘tildi. Email manzilingizni tasdiqlash uchun xat yuborildi."
                : "Ro‘yxatdan o‘tildi, lekin tasdiqlash xatini hozir yuborib bo‘lmadi. Keyinroq qayta urinib ko‘ring.",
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
    [AllowAnonymous]
    public IActionResult Login([FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Login va parolni kiriting." });
        }

        // Login yoki email bilan kirish: '@' bo‘lsa email, aks holda login bo‘yicha qidiriladi.
        // Google orqali yaratilgan hisob (login: google:<sub>) parol tiklangach email bilan kira oladi.
        var identifier = request.Username.Trim();
        var byEmail = identifier.Contains('@');
        var user = _store.Read(() => _store.Users.Values.FirstOrDefault(x => byEmail
            ? string.Equals(x.Email, identifier, StringComparison.OrdinalIgnoreCase)
            : x.Username.Equals(identifier, StringComparison.OrdinalIgnoreCase)));

        // Brute-force hisoblagichi hisob bo‘yicha yuritiladi: login va emailni almashtirib kiritish
        // urinishlar limitini oshirmaydi. Mavjud bo‘lmagan hisob uchun kiritilgan qiymat ishlatiladi.
        var failureKey = $"{HttpContext.Connection.RemoteIpAddress}:{(user is not null ? "user:" + user.Id : "id:" + identifier.ToUpperInvariant())}";
        if (_security.IsLocked(failureKey))
        {
            return LoginLocked(failureKey);
        }

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            _security.RegisterFailure(failureKey);
            _audit.Record(HttpContext, user?.Id, "auth.login", "failure", $"identifier={identifier}");
            if (_security.IsLocked(failureKey))
            {
                return LoginLocked(failureKey);
            }
            return Unauthorized(new { message = "Login yoki parol noto‘g‘ri." });
        }

        if (user.IsBlocked)
        {
            _audit.Record(HttpContext, user.Id, "auth.login", "denied", "blocked_account");
            return Unauthorized(new { message = "Login yoki parol noto‘g‘ri." });
        }

        if (user.IsTotpEnabled)
        {
            if (string.IsNullOrWhiteSpace(request.TotpCode))
            {
                _audit.Record(HttpContext, user.Id, "auth.login", "mfa_required");
                return StatusCode(401, new
                {
                    mfaRequired = true,
                    message = "TOTP 2FA kodini kiriting."
                });
            }

            if (!TryAcceptTotp(user, request.TotpCode))
            {
                var backupAccepted = _store.WriteAuth(() =>
                {
                    if (!TryConsumeBackupCode(user, request.TotpCode))
                    {
                        return false;
                    }

                    _store.SaveUser(user);
                    return true;
                });
                if (!backupAccepted)
                {
                    _security.RegisterFailure(failureKey);
                    _audit.Record(HttpContext, user.Id, "auth.login", "failure", "second factor rejected");
                    if (_security.IsLocked(failureKey))
                    {
                        return LoginLocked(failureKey);
                    }
                    return Unauthorized(new
                    {
                        mfaRequired = true,
                        message = "TOTP yoki zaxira kodi noto‘g‘ri."
                    });
                }
            }
        }

        Request.Cookies.TryGetValue("LabReserve.Session", out var oldSessionId);
        if (!_sessions.TryRotate(oldSessionId, user.Id, out var session) || session is null)
        {
            _audit.Record(HttpContext, user.Id, "auth.login", "denied", "blocked_account");
            return Unauthorized(new { message = "Login yoki parol noto‘g‘ri." });
        }

        _security.ResetFailures(failureKey);
        _audit.Record(HttpContext, user.Id, "auth.login", "success");
        Response.Cookies.Append("LabReserve.Session", session.Id, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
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
                Role = user.Role.ToString(),
                TwoFactorEnabled = user.IsTotpEnabled
            }
        });
    }

    [HttpPost("2fa/setup")]
    public IActionResult SetupTotp([FromBody] TotpSetupRequest request)
    {
        var user = GetAuthenticatedUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Avval tizimga kiring." });
        }

        var wasEnabled = user.IsTotpEnabled;
        string secret;
        if (wasEnabled)
        {
            if (string.IsNullOrWhiteSpace(user.TotpSecret) || !TryAcceptTotp(user, request.CurrentCode))
            {
                return Unauthorized(new { message = "2FA sozlamasini ko‘rish uchun joriy TOTP kodini kiriting." });
            }

            secret = user.TotpSecret;
        }
        else
        {
            var secretBytes = KeyGeneration.GenerateRandomKey(20);
            secret = Base32Encoding.ToString(secretBytes);
            _store.WriteAuth(() =>
            {
                user.TotpSecret = secret;
                user.LastTotpStep = -1;
                user.BackupCodeHashes = [];
                _store.SaveUser(user);
                return true;
            });
        }

        var issuer = Uri.EscapeDataString("LabReserve");
        var account = Uri.EscapeDataString(user.Username);
        var otpauthUri = $"otpauth://totp/{issuer}:{account}?secret={secret}&issuer={issuer}&digits=6&period=30";
        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(otpauthUri, QRCodeGenerator.ECCLevel.Q);
        using var qrCode = new PngByteQRCode(qrCodeData);
        var qrCodeDataUrl = "data:image/png;base64," + Convert.ToBase64String(qrCode.GetGraphic(8));
        return Ok(new
        {
            secret,
            otpauthUri,
            qrCodeDataUrl,
            message = "Authenticator ilovasida QR yoki kalitni qo‘shing, so‘ng kodni tasdiqlang."
        });
    }

    [HttpPost("2fa/verify")]
    public IActionResult VerifyTotp([FromBody] TotpVerifyRequest request)
    {
        var user = GetAuthenticatedUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Avval tizimga kiring." });
        }

        if (string.IsNullOrWhiteSpace(user.TotpSecret))
        {
            return BadRequest(new { message = "Avval 2FA sozlamasini boshlang." });
        }

        if (!TryAcceptTotp(user, request.Code))
        {
            return Unauthorized(new { message = "TOTP kod noto‘g‘ri." });
        }

        var backupCodes = Enumerable.Range(0, 10)
            .Select(_ => GenerateBackupCode())
            .ToArray();
        _store.WriteAuth(() =>
        {
            user.IsTotpEnabled = true;
            user.BackupCodeHashes = backupCodes
                .Select(HashBackupCode)
                .ToList();
            _store.SaveUser(user);
            return true;
        });
        return Ok(new
        {
            message = "TOTP 2FA yoqildi. Zaxira kodlarini xavfsiz joyda saqlang; ular faqat bir marta ko‘rsatiladi.",
            enabled = true,
            backupCodes
        });
    }

    [HttpPost("2fa/disable")]
    public IActionResult DisableTotp([FromBody] TotpVerifyRequest request)
    {
        var user = GetAuthenticatedUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Avval tizimga kiring." });
        }

        if (!user.IsTotpEnabled)
        {
            return Ok(new { message = "TOTP 2FA yoqilmagan.", enabled = false });
        }

        if (string.IsNullOrWhiteSpace(user.TotpSecret))
        {
            return BadRequest(new { message = "TOTP secret topilmadi; 2FA holatini o‘zgartirib bo‘lmadi." });
        }

        if (!TryAcceptTotp(user, request.Code))
        {
            return Unauthorized(new { message = "TOTP kod noto‘g‘ri." });
        }

        _store.WriteAuth(() =>
        {
            user.IsTotpEnabled = false;
            user.TotpSecret = null;
            user.LastTotpStep = -1;
            user.BackupCodeHashes = [];
            _store.SaveUser(user);
            return true;
        });
        return Ok(new { message = "TOTP 2FA o‘chirildi.", enabled = false });
    }

    [HttpPost("password/reset-request")]
    [AllowAnonymous]
    public async Task<IActionResult> PasswordResetRequest(
        [FromBody] PasswordResetRequest request,
        CancellationToken cancellationToken)
    {
        if (!_emailDelivery.IsConfigured)
        {
            return StatusCode(503, new
            {
                message = "Parolni email orqali tiklash hozircha sozlanmagan. SMTP sozlamalarini kiriting."
            });
        }

        var user = _store.Read(() => _store.Users.Values.FirstOrDefault(x =>
            string.Equals(x.Email, request.Email?.Trim(), StringComparison.OrdinalIgnoreCase)));

        if (user is not null)
        {
            var token = _tokens.CreatePasswordResetToken(user.Id);
            var baseUrl = (_configuration["App:PublicBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
            var resetLink = $"{baseUrl}/#reset_token={Uri.EscapeDataString(token)}";
            try
            {
                await _emailDelivery.SendAccountEmailAsync(
                    user.Email!,
                    "LabReserve parolni tiklash",
                    $"Parolni tiklash uchun havola (15 daqiqa amal qiladi): {resetLink}\n\nAgar bu so‘rovni siz yubormagan bo‘lsangiz, xatni e’tiborsiz qoldiring.",
                    cancellationToken);
                _audit.Record(HttpContext, user.Id, "password.reset.request", "email_sent");
            }
            catch (EmailDeliveryException exception)
            {
                _audit.Record(HttpContext, user.Id, "password.reset.request", "delivery_failed", exception.AuditDetail);
            }
        }

        return Ok(new
        {
            message = "Agar bu email hisobga tegishli bo‘lsa, parolni tiklash havolasi yuborildi."
        });
    }

    [HttpPost("password/reset-confirm")]
    [AllowAnonymous]
    public IActionResult PasswordResetConfirm([FromBody] PasswordResetConfirmRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { message = "Tiklash tokenini kiriting." });
        }

        var userId = _tokens.GetPasswordResetTokenUserId(request.Token);
        if (userId is null)
        {
            return BadRequest(new { message = "Tiklash tokeni noto‘g‘ri yoki muddati tugagan." });
        }

        var user = _store.Read(() => _store.Users.TryGetValue(userId, out var found) ? found : null);
        if (user is null)
        {
            return BadRequest(new { message = "Foydalanuvchi topilmadi." });
        }

        var passwordCheck = string.IsNullOrWhiteSpace(request.NewPassword)
            ? (Valid: false, Error: "Yangi parolni kiriting.")
            : _passwordPolicy.Validate(request.NewPassword, user.Username, user.Email);
        if (!passwordCheck.Valid)
        {
            return BadRequest(new { message = passwordCheck.Error });
        }

        if (!string.Equals(_tokens.ConsumePasswordResetToken(request.Token), userId, StringComparison.Ordinal))
        {
            return BadRequest(new { message = "Tiklash tokeni noto‘g‘ri yoki muddati tugagan." });
        }

        var newPasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword, workFactor: 12);
        _store.WriteAuth(() =>
        {
            user.PasswordHash = newPasswordHash;
            _store.SaveUser(user);
            return true;
        });
        _sessions.RevokeAllForUser(user.Id);
        _audit.Record(HttpContext, user.Id, "password.reset.complete", "success");
        return Ok(new { message = "Parol tiklandi. Yoqilgan TOTP 2FA o‘zgarishsiz qoldi." });
    }

    [HttpPost("email/verify")]
    [AllowAnonymous]
    public IActionResult VerifyEmail([FromBody] EmailVerificationRequest request)
    {
        var userId = _tokens.ConsumeEmailVerificationToken(request.Token);
        if (userId is null)
        {
            return BadRequest(new { message = "Email tasdiqlash tokeni noto‘g‘ri yoki muddati tugagan." });
        }

        var user = _store.Read(() => _store.Users.TryGetValue(userId, out var found) ? found : null);
        if (user is null)
        {
            return BadRequest(new { message = "Hisob topilmadi." });
        }

        _store.WriteAuth(() =>
        {
            user.EmailVerified = true;
            _store.SaveUser(user);
            return true;
        });
        _audit.Record(HttpContext, user.Id, "email.verify", "success");
        return Ok(new { message = "Email manzili tasdiqlandi." });
    }

    private async Task<bool> CreateAndSendEmailVerificationAsync(User user, CancellationToken cancellationToken)
    {
        if (!_emailDelivery.IsConfigured || string.IsNullOrWhiteSpace(user.Email))
        {
            return false;
        }

        var token = _tokens.CreateEmailVerificationToken(user.Id);
        var baseUrl = (_configuration["App:PublicBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
        var link = $"{baseUrl}/#verify_email={Uri.EscapeDataString(token)}";
        try
        {
            await _emailDelivery.SendAccountEmailAsync(
                user.Email,
                "LabReserve email tasdiqlash",
                $"Email manzilingizni tasdiqlash uchun havolaga o‘ting (30 daqiqa amal qiladi): {link}",
                cancellationToken);
            return true;
        }
        catch (EmailDeliveryException exception)
        {
            _audit.Record(HttpContext, user.Id, "email.verify.send", "delivery_failed", exception.AuditDetail);
            return false;
        }
    }

    private User? GetAuthenticatedUser()
    {
        var current = User.GetAuthenticatedUser();
        var user = _store.Read(() =>
            _store.Users.TryGetValue(current.Id, out var found) ? found : null);
        if (user is null)
        {
            _audit.Record(HttpContext, current.Id, "authorization.authenticated_action", "denied");
        }
        return user;
    }

    [HttpGet("google")]
    [AllowAnonymous]
    public IActionResult GoogleLogin()
    {
        var clientId = _configuration["GoogleOAuth:ClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
        {
            _audit.Record(HttpContext, null, "auth.google", "denied", "configuration");
            return StatusCode(503, new
            {
                message = "Google OAuth sozlanmagan. GoogleOAuth__ClientId va GoogleOAuth__ClientSecret muhit o‘zgaruvchilarini bering."
            });
        }

        var pending = _oauthState.Create();
        var callback = GoogleCallbackUri();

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

        var cookieOptions = GoogleOAuthStateCookieOptions();
        cookieOptions.Expires = pending.ExpiresAt;
        cookieOptions.MaxAge = TimeSpan.FromMinutes(10);
        Response.Cookies.Append(GoogleOAuthStateCookieName, pending.State, cookieOptions);

        return Redirect(authorizeUrl);
    }

    [HttpGet("google/callback")]
    [AllowAnonymous]
    public async Task<IActionResult> GoogleCallback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken cancellationToken)
    {
        Request.Cookies.TryGetValue(GoogleOAuthStateCookieName, out var browserState);
        Response.Cookies.Delete(GoogleOAuthStateCookieName, GoogleOAuthStateCookieOptions());

        if (!string.IsNullOrWhiteSpace(error))
        {
            _audit.Record(HttpContext, null, "auth.google", "denied", "provider_error");
            return Redirect("/?oauth_error=" + Uri.EscapeDataString(error));
        }

        if (string.IsNullOrWhiteSpace(code)
            || string.IsNullOrWhiteSpace(state)
            || !FixedTimeStateEquals(state, browserState)
            || !_oauthState.TryConsume(state, out var pending)
            || pending is null)
        {
            return GoogleOAuthDenied("invalid_state");
        }

        var clientId = _configuration["GoogleOAuth:ClientId"];
        var clientSecret = _configuration["GoogleOAuth:ClientSecret"];
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return GoogleOAuthDenied("configuration");
        }

        var callback = GoogleCallbackUri();

        var httpClient = _httpClientFactory.CreateClient();
        HttpResponseMessage tokenResponse;
        try
        {
            tokenResponse = await httpClient.PostAsync(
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
        }
        catch (HttpRequestException)
        {
            return GoogleOAuthDenied("token_exchange");
        }

        using var tokenResponseScope = tokenResponse;
        if (!tokenResponseScope.IsSuccessStatusCode)
        {
            return GoogleOAuthDenied("token_exchange");
        }

        await using var tokenStream = await tokenResponseScope.Content.ReadAsStreamAsync(cancellationToken);
        JsonDocument tokenJsonDocument;
        try
        {
            tokenJsonDocument = await JsonDocument.ParseAsync(tokenStream, cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            return GoogleOAuthDenied("token_exchange");
        }

        using var tokenJson = tokenJsonDocument;
        if (tokenJson.RootElement.ValueKind != JsonValueKind.Object
            || !tokenJson.RootElement.TryGetProperty("id_token", out var idTokenElement)
            || idTokenElement.ValueKind != JsonValueKind.String)
        {
            return GoogleOAuthDenied("no_id_token", "invalid_id_token");
        }

        var idToken = idTokenElement.GetString();
        if (string.IsNullOrWhiteSpace(idToken))
        {
            return GoogleOAuthDenied("no_id_token", "invalid_id_token");
        }

        try
        {
            var configuration = await _googleConfigurationManager.GetConfigurationAsync(cancellationToken);

            var validationParameters = new TokenValidationParameters
            {
                ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
                ValidAudience = clientId,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                IssuerSigningKeys = configuration.SigningKeys,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromMinutes(1),
                RequireSignedTokens = true
            };

            var handler = new JwtSecurityTokenHandler();
            handler.MapInboundClaims = false;
            var principal = handler.ValidateToken(idToken, validationParameters, out _);
            var nonce = principal.FindFirst("nonce")?.Value;
            if (!string.Equals(nonce, pending.Nonce, StringComparison.Ordinal))
            {
                return GoogleOAuthDenied("invalid_nonce");
            }

            var subject = principal.FindFirst("sub")?.Value;
            var email = principal.FindFirst("email")?.Value;
            var emailVerified = principal.FindFirst("email_verified")?.Value;
            var name = principal.FindFirst("name")?.Value;
            if (string.IsNullOrWhiteSpace(subject)
                || !string.Equals(emailVerified, "true", StringComparison.OrdinalIgnoreCase))
            {
                return GoogleOAuthDenied("unverified_identity");
            }

            if (string.IsNullOrWhiteSpace(email))
            {
                return GoogleOAuthDenied("missing_email");
            }

            User? user = null;
            var linkRejected = false;
            _store.Write(() =>
            {
                user = _store.Users.Values.FirstOrDefault(x =>
                    string.Equals(x.GoogleSubject, subject, StringComparison.Ordinal));

                if (user is null)
                {
                    var matchingEmail = _store.Users.Values.FirstOrDefault(x =>
                        string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
                    if (matchingEmail is not null && !matchingEmail.EmailVerified)
                    {
                        linkRejected = true;
                        return;
                    }

                    if (matchingEmail is not null)
                    {
                        if (!string.IsNullOrWhiteSpace(matchingEmail.GoogleSubject)
                            && !string.Equals(matchingEmail.GoogleSubject, subject, StringComparison.Ordinal))
                        {
                            linkRejected = true;
                            return;
                        }
                        user = matchingEmail;
                        user.GoogleSubject = subject;
                    }
                    else
                    {
                        user = new User
                        {
                            Id = $"student-google-{subject}",
                            Username = $"google:{subject}",
                            Email = email,
                            EmailVerified = true,
                            GoogleSubject = subject,
                            FullName = !string.IsNullOrWhiteSpace(name) ? name : email,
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
                }
                _store.SaveUser(user);
            });

            if (linkRejected || user is null)
            {
                return GoogleOAuthDenied("verify_local_email_first", "unverified_local_email");
            }

            if (user.IsBlocked)
            {
                return GoogleOAuthDenied("account_blocked", "blocked_account");
            }

            Request.Cookies.TryGetValue("LabReserve.Session", out var oldSessionId);
            if (!_sessions.TryRotate(oldSessionId, user.Id, out var session) || session is null)
            {
                return GoogleOAuthDenied("account_blocked", "blocked_account");
            }

            _audit.Record(HttpContext, user.Id, "auth.google", "success");
            Response.Cookies.Append("LabReserve.Session", session.Id, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                Expires = session.ExpiresAt
            });
            return Redirect("/?oauth=success");
        }
        catch (SecurityTokenException)
        {
            return GoogleOAuthDenied("invalid_id_token");
        }
        catch (ArgumentException)
        {
            return GoogleOAuthDenied("invalid_id_token");
        }
        catch (FormatException)
        {
            return GoogleOAuthDenied("invalid_id_token");
        }
    }

    [HttpGet("me")]
    public IActionResult Me()
    {
        var user = GetAuthenticatedUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Tizimga kirilgan foydalanuvchi topilmadi." });
        }

        return Ok(new
        {
            user = new
            {
                user.Id,
                user.Username,
                user.FullName,
                Role = user.Role.ToString(),
                TwoFactorEnabled = user.IsTotpEnabled
            }
        });
    }

    [HttpPut("me")]
    public IActionResult UpdateProfile([FromBody] UpdateProfileRequest request)
    {
        var user = GetAuthenticatedUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Tizimga kirilgan foydalanuvchi topilmadi." });
        }

        var fullName = request.FullName?.Trim();
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200)
        {
            return BadRequest(new { message = "Ism-familiya 1–200 belgidan iborat bo‘lishi kerak." });
        }

        _store.WriteAuth(() =>
        {
            user.FullName = fullName;
            _store.SaveUser(user);
            return true;
        });
        _audit.Record(HttpContext, user.Id, "profile.update", "success", "fields=fullName");

        return Ok(new
        {
            message = "Profil yangilandi.",
            user = new
            {
                user.Id,
                user.Username,
                user.FullName,
                Role = user.Role.ToString(),
                TwoFactorEnabled = user.IsTotpEnabled
            }
        });
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        var user = GetAuthenticatedUser();
        if (Request.Cookies.TryGetValue("LabReserve.Session", out var sessionId))
        {
            _sessions.Revoke(sessionId);
        }
        _audit.Record(HttpContext, user?.Id, "auth.logout", "success");

        Response.Cookies.Delete("LabReserve.Session", new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            IsEssential = true
        });
        return Ok(new { message = "Tizimdan chiqildi." });
    }

    [HttpPost("logout-all")]
    public IActionResult LogoutAll()
    {
        var user = GetAuthenticatedUser();
        if (user is null)
        {
            return Unauthorized(new { message = "Tizimga kirilgan sessiya talab qilinadi." });
        }

        _sessions.RevokeAllForUser(user.Id);
        _audit.Record(HttpContext, user.Id, "auth.logout_all", "success");
        Response.Cookies.Delete("LabReserve.Session", new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            IsEssential = true
        });
        return Ok(new { message = "Barcha qurilmalardagi sessiyalar bekor qilindi." });
    }

    private static string GenerateBackupCode()
    {
        var value = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
        return string.Join('-', Enumerable.Range(0, 4).Select(i => value.Substring(i * 4, 4)));
    }

    private bool TryAcceptTotp(User user, string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(user.TotpSecret))
        {
            return false;
        }

        return _store.WriteAuth(() =>
        {
            var totp = new Totp(Base32Encoding.ToBytes(user.TotpSecret));
            if (!totp.VerifyTotp(code, out var timeStepMatched, new VerificationWindow(previous: 1, future: 1))
                || timeStepMatched <= user.LastTotpStep)
            {
                return false;
            }

            user.LastTotpStep = timeStepMatched;
            _store.SaveUser(user);
            return true;
        });
    }

    private static string HashBackupCode(string code) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(code.Replace("-", "", StringComparison.Ordinal).ToUpperInvariant())));

    private static bool TryConsumeBackupCode(User user, string code)
    {
        var candidate = Convert.FromHexString(HashBackupCode(code));
        var index = -1;
        for (var i = 0; i < user.BackupCodeHashes.Count; i++)
        {
            var stored = Convert.FromHexString(user.BackupCodeHashes[i]);
            if (System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(candidate, stored))
            {
                index = i;
            }
        }

        if (index < 0)
        {
            return false;
        }

        user.BackupCodeHashes.RemoveAt(index);
        return true;
    }
}

