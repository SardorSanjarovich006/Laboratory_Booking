using System.Net;
using System.Net.Mail;

namespace LaboratoryBooking.Services;

public sealed class EmailDeliveryService
{
    private readonly IConfiguration _configuration;

    public EmailDeliveryService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_configuration["Smtp:Host"])
        && !string.IsNullOrWhiteSpace(_configuration["Smtp:From"]);

    public async Task SendAccountEmailAsync(
        string email,
        string subject,
        string body,
        CancellationToken cancellationToken)
    {
        var host = _configuration["Smtp:Host"];
        var from = _configuration["Smtp:From"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
        {
            throw new InvalidOperationException("SMTP email delivery is not configured.");
        }

        using var message = new MailMessage(from, email, subject, body);
        using var client = new SmtpClient(host, int.TryParse(_configuration["Smtp:Port"], out var port) ? port : 587)
        {
            EnableSsl = !string.Equals(_configuration["Smtp:EnableSsl"], "false", StringComparison.OrdinalIgnoreCase),
            Credentials = string.IsNullOrWhiteSpace(_configuration["Smtp:Username"])
                ? CredentialCache.DefaultNetworkCredentials
                : new NetworkCredential(_configuration["Smtp:Username"], _configuration["Smtp:Password"])
        };

        cancellationToken.ThrowIfCancellationRequested();
        await client.SendMailAsync(message, cancellationToken);
    }
}
