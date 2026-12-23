using AngularChat.Api.Models;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Mail;

namespace AngularChat.Api.Services;

public sealed class SmtpEmailSender(
    IOptions<SmtpSettings> options,
    ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly SmtpSettings _settings = options.Value;

    public async Task SendAsync(
        string recipient,
        string subject,
        string body,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_settings.Host)
            || string.IsNullOrWhiteSpace(_settings.From))
        {
            throw new InvalidOperationException("SMTP configuration is incomplete.");
        }

        using var message = new MailMessage(
            _settings.From,
            recipient,
            subject,
            body);

        using var client = new SmtpClient(_settings.Host, _settings.Port)
        {
            EnableSsl = _settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };

        if (!string.IsNullOrWhiteSpace(_settings.Username))
        {
            client.Credentials = new NetworkCredential(
                _settings.Username,
                _settings.Password);
            client.UseDefaultCredentials = false;
        }

        try
        {
            await client.SendMailAsync(message, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not send verification email to {Email}", recipient);
            throw;
        }
    }
}
