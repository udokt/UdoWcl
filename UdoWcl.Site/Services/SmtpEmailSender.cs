using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace UdoWcl.Site.Services;

public class SmtpEmailSender : IEmailSender
{
    private readonly EmailSettings _settings;
    private readonly ILogger<SmtpEmailSender> _logger;

    public SmtpEmailSender(IOptions<EmailSettings> opts, ILogger<SmtpEmailSender> logger)
    {
        _settings = opts.Value;
        _logger = logger;
    }

    public async Task SendAsync(string to, string subject, string htmlBody)
    {
        if (string.IsNullOrWhiteSpace(_settings.Host))
        {
            _logger.LogWarning("Email not configured — skipping send to {To} / subject: {Subject}", to, subject);
            return;
        }

        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(_settings.FromName ?? _settings.From, _settings.From));
        msg.To.Add(MailboxAddress.Parse(to));
        msg.Subject = subject;

        var bodyBuilder = new BodyBuilder { HtmlBody = htmlBody };
        msg.Body = bodyBuilder.ToMessageBody();

        try
        {
            using var client = new SmtpClient();

            if (_settings.AcceptAnyCertificate)
            {
                client.ServerCertificateValidationCallback = (s, c, h, e) => true;
            }

            // Use SSL on connect for port 465, otherwise let MailKit decide
            var secure = _settings.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.Auto;
            await client.ConnectAsync(_settings.Host, _settings.Port, secure);

            if (!string.IsNullOrWhiteSpace(_settings.User))
            {
                await client.AuthenticateAsync(_settings.User, _settings.Password);
            }

            await client.SendAsync(new SmtpSendRequest(msg));
            await client.DisconnectAsync(true);

            _logger.LogInformation("Email sent to {To} — {Subject}", to, subject);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email to {To}", to);
            throw;
        }
    }
}
