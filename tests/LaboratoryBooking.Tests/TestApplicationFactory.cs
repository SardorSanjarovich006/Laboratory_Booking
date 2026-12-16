using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LaboratoryBooking.Tests;

internal sealed class TestApplicationFactory : WebApplicationFactory<Program>
{
    private static readonly string[] EnvironmentKeys =
    [
        "Database__Path",
        "App__DataProtectionKey",
        "SEED__StudentPassword",
        "SEED__LabAssistantPassword",
        "SEED__DepartmentHeadPassword",
        "GoogleOAuth__ClientId",
        "GoogleOAuth__ClientSecret"
    ];

    private readonly Dictionary<string, string?> _originalEnvironment;
    private readonly string _contentRoot;
    private readonly bool _ownsDatabase;
    private readonly FakeGoogleHttpClientFactory _googleHttpClientFactory = new();
    private readonly IReadOnlyDictionary<string, string?> _extraConfiguration;

    public TestApplicationFactory(
        string? databasePath = null,
        IReadOnlyDictionary<string, string?>? extraConfiguration = null)
    {
        _extraConfiguration = extraConfiguration ?? new Dictionary<string, string?>();
        _contentRoot = Path.Combine(Path.GetTempPath(), "LaboratoryBooking.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_contentRoot, "Resources"));
        File.Copy(
            Path.Combine(AppContext.BaseDirectory, "Resources", "common-passwords.txt"),
            Path.Combine(_contentRoot, "Resources", "common-passwords.txt"));

        _ownsDatabase = databasePath is null;
        DatabasePath = databasePath ?? Path.Combine(_contentRoot, "test.db");
        _originalEnvironment = EnvironmentKeys.ToDictionary(
            key => key,
            Environment.GetEnvironmentVariable,
            StringComparer.Ordinal);

        Environment.SetEnvironmentVariable("Database__Path", DatabasePath);
        Environment.SetEnvironmentVariable("App__DataProtectionKey", Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray()));
        Environment.SetEnvironmentVariable("SEED__StudentPassword", "TestOnly-Student-Password-93");
        Environment.SetEnvironmentVariable("SEED__LabAssistantPassword", "TestOnly-Lab-Password-93");
        Environment.SetEnvironmentVariable("SEED__DepartmentHeadPassword", "TestOnly-Head-Password-93");
        Environment.SetEnvironmentVariable("GoogleOAuth__ClientId", "test-google-client-id");
        Environment.SetEnvironmentVariable("GoogleOAuth__ClientSecret", "test-google-client-secret");
    }

    public string DatabasePath { get; }

    public FakeGoogleHttpClientFactory GoogleHttpClientFactory => _googleHttpClientFactory;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseContentRoot(_contentRoot);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Path"] = DatabasePath,
                ["App:DataProtectionKey"] = Environment.GetEnvironmentVariable("App__DataProtectionKey"),
                ["SEED:StudentPassword"] = "TestOnly-Student-Password-93",
                ["SEED:LabAssistantPassword"] = "TestOnly-Lab-Password-93",
                ["SEED:DepartmentHeadPassword"] = "TestOnly-Head-Password-93",
                ["GoogleOAuth:ClientId"] = "test-google-client-id",
                ["GoogleOAuth:ClientSecret"] = "test-google-client-secret"
            });
            configuration.AddInMemoryCollection(_extraConfiguration);
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IConfigurationManager<OpenIdConnectConfiguration>>();
            services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
                new StaticOpenIdConfigurationManager());

            services.RemoveAll<IHttpClientFactory>();
            services.AddSingleton<IHttpClientFactory>(_googleHttpClientFactory);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        SqliteConnection.ClearAllPools();
        foreach (var (key, value) in _originalEnvironment)
        {
            Environment.SetEnvironmentVariable(key, value);
        }

        if (_ownsDatabase)
        {
            DeleteFile(DatabasePath);
            DeleteFile(DatabasePath + "-shm");
            DeleteFile(DatabasePath + "-wal");
        }

        if (Directory.Exists(_contentRoot))
        {
            Directory.Delete(_contentRoot, recursive: true);
        }
    }

    private static void DeleteFile(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

internal sealed class FakeGoogleHttpClientFactory : IHttpClientFactory
{
    public string? IdToken { get; set; }

    public HttpStatusCode BrevoStatus { get; set; } = HttpStatusCode.Created;

    public List<RecordedRequest> Requests { get; } = [];

    public HttpClient CreateClient(string name) => new(new StubHttpMessageHandler(this));

    public sealed record RecordedRequest(HttpMethod Method, Uri? Uri, string? ApiKey, string Body);

    private sealed class StubHttpMessageHandler(FakeGoogleHttpClientFactory owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var apiKey = request.Headers.TryGetValues("api-key", out var values) ? values.FirstOrDefault() : null;
            lock (owner.Requests)
            {
                owner.Requests.Add(new RecordedRequest(request.Method, request.RequestUri, apiKey, body));
            }

            if (request.RequestUri?.Host == "api.brevo.com")
            {
                return new HttpResponseMessage(owner.BrevoStatus)
                {
                    Content = new StringContent("{\"messageId\":\"<test@brevo>\"}")
                };
            }

            var status = owner.IdToken is null ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
            var responseBody = owner.IdToken is null
                ? "{\"error\":\"test-token-endpoint\"}"
                : JsonSerializer.Serialize(new { id_token = owner.IdToken });
            return new HttpResponseMessage(status) { Content = new StringContent(responseBody) };
        }
    }
}

internal sealed class StaticOpenIdConfigurationManager : IConfigurationManager<OpenIdConnectConfiguration>
{
    private readonly OpenIdConnectConfiguration _configuration = new()
    {
        Issuer = "https://accounts.google.com"
    };

    public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
    {
        return Task.FromResult(_configuration);
    }

    public void RequestRefresh()
    {
    }
}

internal static class SecurityTestHelpers
{
    public static HttpClient CreateClient(TestApplicationFactory factory)
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
    }

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? cookie = null,
        object? body = null,
        bool includeCsrfHeader = true)
    {
        var request = new HttpRequestMessage(method, path);
        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        if (includeCsrfHeader)
        {
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    public static async Task<string> LoginAsync(
        HttpClient client,
        string username,
        string password,
        string? existingCookie = null)
    {
        using var response = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/login",
            existingCookie,
            new { username, password });
        response.EnsureSuccessStatusCode();
        return GetCookiePair(response, "LabReserve.Session");
    }

    public static string GetCookiePair(HttpResponseMessage response, string name)
    {
        var setCookie = response.Headers.GetValues("Set-Cookie")
            .FirstOrDefault(value => value.StartsWith(name + "=", StringComparison.Ordinal));
        Assert.NotNull(setCookie);
        return setCookie!.Split(';', 2)[0];
    }

    public static string GetQueryValue(Uri uri, string name)
    {
        foreach (var component in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = component.Split('=', 2);
            if (string.Equals(Uri.UnescapeDataString(pair[0]), name, StringComparison.Ordinal))
            {
                return Uri.UnescapeDataString(pair.Length == 2 ? pair[1].Replace('+', ' ') : string.Empty);
            }
        }

        throw new InvalidOperationException($"Query parameter {name} was not present.");
    }

    public static void AddVictimBooking(TestApplicationFactory factory, Guid bookingId)
    {
        var store = factory.Services.GetRequiredService<InMemoryStore>();
        var victim = new User
        {
            Id = "victim-student",
            Username = "victim",
            FullName = "Victim Student",
            Email = "victim@example.test",
            EmailVerified = true,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Victim-Password-Only-Test", workFactor: 4),
            Role = UserRole.Student
        };
        var now = DateTimeOffset.UtcNow;

        store.Write(() =>
        {
            store.Users[victim.Id] = victim;
            store.SaveUser(victim);
            store.Certificates[victim.Id] = new SafetyCertificate
            {
                StudentId = victim.Id,
                SafetyInstructionCompleted = true,
                IssuedAt = now.AddDays(-1),
                ExpiresAt = now.AddDays(60),
                IsActive = true
            };
            store.Bookings[bookingId] = new Booking
            {
                Id = bookingId,
                EquipmentId = 1,
                StudentId = victim.Id,
                StartAt = now.AddDays(1),
                EndAt = now.AddDays(1).AddHours(1),
                Status = BookingStatus.Pending,
                CreatedAt = now
            };
        });
    }
}
