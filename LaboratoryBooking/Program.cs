using LaboratoryBooking.Models;
using LaboratoryBooking.Authorization;
using LaboratoryBooking.Middleware;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
LoadLocalEnvironmentFile(builder.Environment.ContentRootPath);
builder.Configuration.AddEnvironmentVariables();

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});
const string sessionScheme = "LabReserve.Session";
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = sessionScheme;
        options.DefaultChallengeScheme = sessionScheme;
        options.DefaultForbidScheme = sessionScheme;
    })
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(sessionScheme, _ => { });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    foreach (var permission in Enum.GetValues<Permission>())
    {
        options.AddPolicy(permission.ToString(), policy => policy
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission)));
    }

    options.AddPolicy(AuthorizationPolicies.ViewCertificatesOrOwn, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new PermissionRequirement(Permission.ViewCertificates, Permission.ViewOwnCertificate)));
});
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(_ =>
    new ConfigurationManager<OpenIdConnectConfiguration>(
        "https://accounts.google.com/.well-known/openid-configuration",
        new OpenIdConnectConfigurationRetriever()));
builder.Services.AddSingleton<TotpSecretProtector>();
builder.Services.AddSingleton<SecurityDatabase>();
builder.Services.AddSingleton<InMemoryStore>();
builder.Services.AddSingleton<AbacPolicyService>();
builder.Services.AddSingleton<GoogleOAuthStateService>();
builder.Services.AddSingleton<SecurityProtectionService>();
builder.Services.AddSingleton<SessionService>();
builder.Services.AddSingleton<RbacPolicyService>();
builder.Services.AddSingleton<SecurityAuditService>();
builder.Services.AddSingleton<OneTimeTokenService>();
builder.Services.AddSingleton<PasswordPolicyService>();
builder.Services.AddSingleton<EmailDeliveryService>();
builder.Services.AddHttpClient();
builder.Services.AddHostedService<CertificateExpirationWorker>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseHttpsRedirection();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<CsrfProtectionMiddleware>();
app.MapControllers();

app.Run();

static void LoadLocalEnvironmentFile(string contentRoot)
{
    var file = Path.Combine(contentRoot, ".env");
    if (!File.Exists(file))
    {
        return;
    }

    foreach (var rawLine in File.ReadLines(file))
    {
        var line = rawLine.Trim();
        if (line.Length == 0 || line.StartsWith('#'))
        {
            continue;
        }

        var separator = line.IndexOf('=');
        if (separator <= 0)
        {
            continue;
        }

        var key = line[..separator].Trim();
        var value = line[(separator + 1)..].Trim().Trim('"', '\'');
        if (Environment.GetEnvironmentVariable(key) is null)
        {
            Environment.SetEnvironmentVariable(key, value);
        }
    }
}

public partial class Program { }
