using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;

namespace LaboratoryBooking.Services;

/// <summary>
/// Hisob xatlarini (email tasdiqlash, parolni tiklash) yuboradi.
/// Brevo:ApiKey berilgan bo‘lsa Brevo HTTP API (HTTPS, 443-port) ishlatiladi — bu tashqi SMTP
/// portlari bloklangan xostinglarda ham ishlaydi. Aks holda oddiy SMTP ishlatiladi.
/// </summary>
public sealed class EmailDeliveryService
{
    public const string BrevoHttpClientName = "brevo";
    private static readonly Uri BrevoSendEmailUri = new("https://api.brevo.com/v3/smtp/email");

    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;

    public EmailDeliveryService(IConfiguration configuration, IHttpClientFactory httpClientFactory)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
    }

    private string? From => _configuration["Smtp:From"];

    private string? BrevoApiKey => _configuration["Brevo:ApiKey"];

    private bool UsesBrevoApi => !string.IsNullOrWhiteSpace(BrevoApiKey);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(From)
        && (UsesBrevoApi || !string.IsNullOrWhiteSpace(_configuration["Smtp:Host"]));

    public async Task SendAccountEmailAsync(
        string email,
        string subject,
        string body,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Email delivery is not configured.");
        }

        if (UsesBrevoApi)
        {
            await SendWithBrevoApiAsync(email, subject, body, cancellationToken);
        }
        else
        {
            await SendWithSmtpAsync(email, subject, body, cancellationToken);
        }
    }

    private async Task SendWithBrevoApiAsync(
        string email,
        string subject,
        string body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BrevoSendEmailUri)
        {
            Content = JsonContent.Create(new
            {
                sender = new { name = "LabReserve", email = From },
                to = new[] { new { email } },
                subject,
                textContent = body
            })
        };
        request.Headers.Add("api-key", BrevoApiKey);
        request.Headers.Accept.ParseAdd("application/json");

        HttpResponseMessage response;
        try
        {
            response = await _httpClientFactory.CreateClient(BrevoHttpClientName)
                .SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new EmailDeliveryException("provider=brevo;error=connection", exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                // Faqat status kodi auditga yoziladi; kalit yoki javob tanasi yozilmaydi.
                throw new EmailDeliveryException($"provider=brevo;status={(int)response.StatusCode}");
            }
        }
    }

    private async Task SendWithSmtpAsync(
        string email,
        string subject,
        string body,
        CancellationToken cancellationToken)
    {
        using var message = new MailMessage(From!, email, subject, body);
        using var client = new SmtpClient(
            _configuration["Smtp:Host"],
            int.TryParse(_configuration["Smtp:Port"], out var port) ? port : 587)
        {
            EnableSsl = !string.Equals(_configuration["Smtp:EnableSsl"], "false", StringComparison.OrdinalIgnoreCase),
            Credentials = string.IsNullOrWhiteSpace(_configuration["Smtp:Username"])
                ? CredentialCache.DefaultNetworkCredentials
                : new NetworkCredential(_configuration["Smtp:Username"], _configuration["Smtp:Password"])
        };

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await client.SendMailAsync(message, cancellationToken);
        }
        catch (SmtpException exception)
        {
            throw new EmailDeliveryException($"provider=smtp;status={exception.StatusCode}", exception);
        }
    }
}

public sealed class EmailDeliveryException(string auditDetail, Exception? innerException = null)
    : Exception("Email delivery failed.", innerException)
{
    /// <summary>Audit jurnaliga yoziladigan, maxfiy ma’lumotsiz qisqa sabab.</summary>
    public string AuditDetail { get; } = auditDetail;
}
