using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;
using Microsoft.IdentityModel.Tokens;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace LaboratoryBooking.Tests;

public sealed class SecurityRegressionTests
{
    private const string StudentPassword = "TestOnly-Student-Password-93";
    private const string LabPassword = "TestOnly-Lab-Password-93";
    private const string HeadPassword = "TestOnly-Head-Password-93";

    [Fact]
    public async Task T1_Idor_StudentCannotCancelAnotherStudentsBooking()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var victimBookingId = Guid.NewGuid();
        SecurityTestHelpers.AddVictimBooking(factory, victimBookingId);
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Patch,
            $"/api/bookings/{victimBookingId}/cancel",
            studentCookie);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task T2_VerticalPrivilegeEscalation_StudentCannotListUsers()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/users",
            studentCookie);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task T3_HorizontalPrivilegeEscalation_StudentSeesOnlyOwnCertificate()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        SecurityTestHelpers.AddVictimBooking(factory, Guid.NewGuid());
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/certificates",
            studentCookie);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var certificateOwners = json.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("studentId").GetString())
            .ToArray();
        Assert.Contains("student-1", certificateOwners);
        Assert.DoesNotContain("victim-student", certificateOwners);
    }

    [Fact]
    public async Task T4_MassAssignment_RegisterCannotAssignDepartmentHeadRole()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var username = "massassign-" + Guid.NewGuid().ToString("N")[..8];

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/register",
            body: new
            {
                username,
                password = "Strong-Register-Password-85!",
                fullName = "Privilege Test",
                role = "DepartmentHead",
                email = $"{username}@example.test"
            });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var store = factory.Services.GetRequiredService<InMemoryStore>();
        Assert.False(store.Read(() => store.Users.Values.Any(user => user.Username == username)));
    }

    [Fact]
    public async Task T4_MassAssignment_ProfileUpdateIgnoresRoleField()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Put,
            "/api/auth/me",
            studentCookie,
            new
            {
                fullName = "Yangilangan Talaba",
                role = "DepartmentHead",
                isBlocked = false,
                emailVerified = true
            });
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        using var adminAttempt = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/users",
            studentCookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var returnedUser = json.RootElement.GetProperty("user");
        Assert.Equal("Yangilangan Talaba", returnedUser.GetProperty("fullName").GetString());
        Assert.Equal("Student", returnedUser.GetProperty("role").GetString());

        var store = factory.Services.GetRequiredService<InMemoryStore>();
        var stored = store.Read(() => store.Users["student-1"]);
        Assert.Equal(UserRole.Student, stored.Role);
        Assert.Equal("Yangilangan Talaba", stored.FullName);
        Assert.Equal(HttpStatusCode.Forbidden, adminAttempt.StatusCode);
    }

    [Fact]
    public async Task A3_PasswordPolicy_RejectsCommonPasswordFromList()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/register",
            body: new
            {
                username = "policy-check",
                password = "basketball",
                fullName = "Policy Test",
                role = "Student",
                email = "policy-check@example.test"
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("keng tarqalgan", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A10_PasswordReset_SendsEmailThroughBrevoApiWithoutRevealingAccount()
    {
        using var factory = new TestApplicationFactory(extraConfiguration: new Dictionary<string, string?>
        {
            ["Brevo:ApiKey"] = "test-brevo-api-key",
            ["Smtp:From"] = "sender@example.test"
        });
        using var client = SecurityTestHelpers.CreateClient(factory);

        using var known = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/password/reset-request",
            body: new { email = "student@example.edu" });
        using var unknown = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/password/reset-request",
            body: new { email = "nobody@example.test" });

        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());

        var sent = Assert.Single(factory.GoogleHttpClientFactory.Requests, r => r.Uri?.Host == "api.brevo.com");
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("test-brevo-api-key", sent.ApiKey);
        using var payload = JsonDocument.Parse(sent.Body);
        Assert.Equal("sender@example.test", payload.RootElement.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("student@example.edu", payload.RootElement.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Contains("reset_token=", payload.RootElement.GetProperty("textContent").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task T5_BruteForce_TenWrongPasswordsTriggerRateLimit()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            using var response = await SecurityTestHelpers.SendAsync(
                client,
                HttpMethod.Post,
                "/api/auth/login",
                body: new { username = "student", password = $"wrong-password-{attempt}" });

            Assert.Equal(
                attempt < 5 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests,
                response.StatusCode);
        }
    }

    [Fact]
    public async Task A1_Login_AcceptsEmailInsteadOfUsername()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);

        var cookie = await SecurityTestHelpers.LoginAsync(client, "STUDENT@example.edu", StudentPassword);
        using var me = await SecurityTestHelpers.SendAsync(client, HttpMethod.Get, "/api/auth/me", cookie);
        using var json = JsonDocument.Parse(await me.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("student-1", json.RootElement.GetProperty("user").GetProperty("id").GetString());
    }

    [Fact]
    public async Task A1_GoogleCreatedAccount_CanSignInWithEmailAfterPasswordIsSet()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        const string password = "Google-User-Own-Password-71";
        var store = factory.Services.GetRequiredService<InMemoryStore>();
        store.WriteAuth(() =>
        {
            var user = new User
            {
                Id = "student-google-1234567890",
                Username = "google:1234567890",
                Email = "google.user@example.test",
                EmailVerified = true,
                GoogleSubject = "1234567890",
                FullName = "Google User",
                // Parol tiklash oqimidan keyingi holat: foydalanuvchi o‘z parolini qo‘ygan.
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
                Role = UserRole.Student
            };
            store.Users[user.Id] = user;
            store.SaveUser(user);
            return true;
        });

        var cookie = await SecurityTestHelpers.LoginAsync(client, "google.user@example.test", password);

        Assert.StartsWith("LabReserve.Session=", cookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task T5_BruteForce_AlternatingUsernameAndEmailSharesOneLimit()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);

        for (var attempt = 1; attempt <= 6; attempt++)
        {
            using var response = await SecurityTestHelpers.SendAsync(
                client,
                HttpMethod.Post,
                "/api/auth/login",
                body: new
                {
                    username = attempt % 2 == 0 ? "student@example.edu" : "student",
                    password = $"wrong-password-{attempt}"
                });

            Assert.Equal(
                attempt < 5 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests,
                response.StatusCode);
        }
    }

    [Fact]
    public async Task A1_Register_RejectsUsernameContainingAtSign()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/register",
            body: new
            {
                username = "student@example.edu",
                password = "Strong-Register-Password-85!",
                fullName = "Email Squatter",
                role = "Student",
                email = "squatter@example.test"
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task T6_SessionFixation_LoginReplacesAttackerChosenCookie()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        const string attackerCookie = "LabReserve.Session=attacker-controlled-session";

        var newCookie = await SecurityTestHelpers.LoginAsync(
            client,
            "student",
            StudentPassword,
            attackerCookie);

        Assert.NotEqual(attackerCookie, newCookie);
        using var oldSession = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/auth/me",
            attackerCookie);
        using var newSession = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/auth/me",
            newCookie);

        Assert.Equal(HttpStatusCode.Unauthorized, oldSession.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newSession.StatusCode);
    }

    [Fact]
    public async Task T7_Logout_RevokesThePreviouslyIssuedCookie()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var cookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);

        using var logout = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/logout",
            cookie);
        using var oldSession = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/auth/me",
            cookie);

        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oldSession.StatusCode);
    }

    [Fact]
    public async Task T8_OAuthCallbackWithoutStateIsRejected()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/auth/google/callback?code=fake-code");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/?oauth_error=invalid_state", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task T8_OAuthCallbackWithMismatchedStateIsRejected()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        using var start = await SecurityTestHelpers.SendAsync(client, HttpMethod.Get, "/api/auth/google");
        var stateCookie = SecurityTestHelpers.GetCookiePair(start, "LabReserve.GoogleOAuth.State");

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/auth/google/callback?code=fake-code&state=attacker-state",
            stateCookie);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/?oauth_error=invalid_state", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task T9_OAuthRejectsIdTokenSignedByUntrustedKey()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        using var start = await SecurityTestHelpers.SendAsync(client, HttpMethod.Get, "/api/auth/google");
        var stateCookie = SecurityTestHelpers.GetCookiePair(start, "LabReserve.GoogleOAuth.State");
        var authorizeUri = start.Headers.Location;
        Assert.NotNull(authorizeUri);
        var state = SecurityTestHelpers.GetQueryValue(authorizeUri!, "state");
        var nonce = SecurityTestHelpers.GetQueryValue(authorizeUri!, "nonce");
        factory.GoogleHttpClientFactory.IdToken = CreateUntrustedGoogleIdToken(nonce);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            $"/api/auth/google/callback?code=stubbed-code&state={Uri.EscapeDataString(state)}",
            stateCookie);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("oauth_error=invalid_id_token", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task T10_OpenRedirect_OAuthErrorCannotRedirectToExternalHost()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);

        using var response = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/auth/google/callback?error=https%3A%2F%2Fevil.example%2Flanding");
        var location = response.Headers.Location?.ToString();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(location);
        Assert.StartsWith("/?oauth_error=", location!, StringComparison.Ordinal);
        Assert.False(Uri.TryCreate(location, UriKind.Absolute, out _));
    }

    [Fact]
    public async Task T11_Csrf_MutatingRequestWithoutCustomHeaderIsRejected()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var cookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);

        using var rejected = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/logout",
            cookie,
            includeCsrfHeader: false);
        using var stillAuthenticated = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Get,
            "/api/auth/me",
            cookie);

        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stillAuthenticated.StatusCode);
    }

    [Fact]
    public async Task T11_Csrf_CrossSiteRoleChangeFormIsRejected()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var headCookie = await SecurityTestHelpers.LoginAsync(client, "head", HeadPassword);

        // Boshqa saytdagi forma brauzer cookie’sini yuboradi, lekin X-Requested-With sarlavhasini qo‘sha olmaydi.
        var forged = new HttpRequestMessage(HttpMethod.Put, "/api/users/student-1/role")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["role"] = "DepartmentHead" })
        };
        forged.Headers.TryAddWithoutValidation("Cookie", headCookie);
        forged.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        using var rejected = await client.SendAsync(forged);

        var store = factory.Services.GetRequiredService<InMemoryStore>();
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal(UserRole.Student, store.Read(() => store.Users["student-1"].Role));

        // Nazorat: xuddi shu sessiya bilan ilovaning o‘z so‘rovi (sarlavha bilan) muvaffaqiyatli bo‘ladi,
        // demak 403 RBAC emas, aynan CSRF himoyasi tufayli.
        using var legitimate = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Put,
            "/api/users/student-1/role",
            headCookie,
            new { role = "LabAssistant" });
        Assert.Equal(HttpStatusCode.OK, legitimate.StatusCode);
        Assert.Equal(UserRole.LabAssistant, store.Read(() => store.Users["student-1"].Role));
    }

    [Fact]
    public async Task T12_ExpiredCertificate_DeniesNewBooking()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var labCookie = await SecurityTestHelpers.LoginAsync(client, "lab", LabPassword);
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);
        using var expiry = await ExpireStudentCertificateAsync(client, labCookie);
        var (start, end) = FutureBookingTimes();

        using var booking = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/bookings?equipmentId=1",
            studentCookie,
            new { startAt = start, endAt = end });

        Assert.Equal(HttpStatusCode.OK, expiry.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, booking.StatusCode);
    }

    [Fact]
    public async Task T12_ExpiredCertificate_DeniesCheckOutOfPreviouslyApprovedBooking()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);
        var headCookie = await SecurityTestHelpers.LoginAsync(client, "head", HeadPassword);
        var labCookie = await SecurityTestHelpers.LoginAsync(client, "lab", LabPassword);
        var (start, end) = FutureBookingTimes();
        using var bookingResponse = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/bookings?equipmentId=1",
            studentCookie,
            new { startAt = start, endAt = end });
        Assert.Equal(HttpStatusCode.Created, bookingResponse.StatusCode);
        using var bookingJson = JsonDocument.Parse(await bookingResponse.Content.ReadAsStringAsync());
        var bookingId = bookingJson.RootElement.GetProperty("id").GetGuid();

        using var approval = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Patch,
            $"/api/bookings/{bookingId}/approve",
            headCookie);
        using var expiry = await ExpireStudentCertificateAsync(client, labCookie);
        using var checkOut = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Patch,
            $"/api/bookings/{bookingId}/check-out",
            labCookie);

        Assert.Equal(HttpStatusCode.OK, approval.StatusCode);
        Assert.Equal(HttpStatusCode.OK, expiry.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, checkOut.StatusCode);
    }

    [Fact]
    public async Task T12_ExpiredCertificate_RemainsExpiredAfterApplicationRestart()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"labbooking-restart-{Guid.NewGuid():N}.db");
        try
        {
            using (var firstFactory = new TestApplicationFactory(databasePath))
            using (var firstClient = SecurityTestHelpers.CreateClient(firstFactory))
            {
                var labCookie = await SecurityTestHelpers.LoginAsync(firstClient, "lab", LabPassword);
                using var expiry = await ExpireStudentCertificateAsync(firstClient, labCookie);
                Assert.Equal(HttpStatusCode.OK, expiry.StatusCode);
            }

            using var restartedFactory = new TestApplicationFactory(databasePath);
            using var restartedClient = SecurityTestHelpers.CreateClient(restartedFactory);
            var restartedLabCookie = await SecurityTestHelpers.LoginAsync(restartedClient, "lab", LabPassword);
            using var response = await SecurityTestHelpers.SendAsync(
                restartedClient,
                HttpMethod.Get,
                "/api/certificates",
                restartedLabCookie);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var certificate = json.RootElement.EnumerateArray()
                .Single(item => item.GetProperty("studentId").GetString() == "student-1");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(certificate.GetProperty("isActive").GetBoolean());
            Assert.False(certificate.GetProperty("isCurrentlyValid").GetBoolean());
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task T12_StudentWithoutSafetyInstruction_CannotBookEquipment()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var username = "untrained-" + Guid.NewGuid().ToString("N")[..8];
        const string password = "Vastly!Secure-9430";
        using var registration = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/register",
            body: new
            {
                username,
                password,
                fullName = "Untrained Student",
                role = "Student",
                email = $"{username}@example.test"
            });
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, username, password);
        var (start, end) = FutureBookingTimes();

        using var booking = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/bookings?equipmentId=1",
            studentCookie,
            new { startAt = start, endAt = end });

        Assert.Equal(HttpStatusCode.Forbidden, booking.StatusCode);
    }

    [Fact]
    public async Task T12_BookingWithPastStartTime_IsRejected()
    {
        using var factory = new TestApplicationFactory();
        using var client = SecurityTestHelpers.CreateClient(factory);
        var studentCookie = await SecurityTestHelpers.LoginAsync(client, "student", StudentPassword);
        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        var end = DateTimeOffset.UtcNow.AddMinutes(10);

        using var booking = await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/bookings?equipmentId=1",
            studentCookie,
            new { startAt = start, endAt = end });

        Assert.Equal(HttpStatusCode.BadRequest, booking.StatusCode);
    }

    private static async Task<HttpResponseMessage> ExpireStudentCertificateAsync(
        HttpClient client,
        string labCookie)
    {
        return await SecurityTestHelpers.SendAsync(
            client,
            HttpMethod.Post,
            "/api/students/student-1/certificate/expire",
            labCookie,
            new { });
    }

    private static (DateTimeOffset Start, DateTimeOffset End) FutureBookingTimes()
    {
        var start = DateTimeOffset.UtcNow.AddDays(1);
        return (start, start.AddHours(1));
    }

    private static string CreateUntrustedGoogleIdToken(string nonce)
    {
        using var attackerKey = RSA.Create(2048);
        var signingCredentials = new SigningCredentials(
            new RsaSecurityKey(attackerKey),
            SecurityAlgorithms.RsaSha256);
        var token = new JwtSecurityToken(
            issuer: "https://accounts.google.com",
            audience: "test-google-client-id",
            claims:
            [
                new Claim("sub", "attacker-subject"),
                new Claim("email", "attacker@example.test"),
                new Claim("email_verified", "true"),
                new Claim("nonce", nonce)
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: signingCredentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static void DeleteDatabaseFiles(string databasePath)
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { databasePath, databasePath + "-shm", databasePath + "-wal" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
