using LaboratoryBooking.Models;
using LaboratoryBooking.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSingleton<InMemoryStore>();
builder.Services.AddSingleton<AbacPolicyService>();
builder.Services.AddSingleton<GoogleOAuthStateService>();
builder.Services.AddSingleton<SecurityProtectionService>();
builder.Services.AddSingleton<SessionService>();
builder.Services.AddSingleton<RbacPolicyService>();
builder.Services.AddHttpClient();
builder.Services.AddHostedService<CertificateExpirationWorker>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapControllers();

app.Run();
