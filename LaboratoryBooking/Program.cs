using LaboratoryBooking.Models;
using LaboratoryBooking.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSingleton<InMemoryStore>();
builder.Services.AddSingleton<AbacPolicyService>();
builder.Services.AddHostedService<CertificateExpirationWorker>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/", () => Results.Ok(new
{
    system = "Laboratoriya jihozlarini band qilish",
    student = "JONIMQULOV SARDOR SANJAR O‘G‘LI",
    group = "AMIT-KUN-AX-UZ-2402",
    variant = 21,
    demoHeader = "X-User-Id",
    demoUsers = new[] { "student-1", "lab-1", "head-1" }
}));

app.Run();
