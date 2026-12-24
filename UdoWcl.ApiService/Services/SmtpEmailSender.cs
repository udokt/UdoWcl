using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace UdoWcl.ApiService.Services;

public class EmailSettings
{
    public string Host                 { get; set; } = string.Empty;
    public int    Port                 { get; set; } = 587;
    public string User                 { get; set; } = string.Empty;
    public string Password             { get; set; } = string.Empty;
    public string From                 { get; set; } = string.Empty;
    public string FromName             { get; set; } = "udo";
    public bool   AcceptAnyCertificate { get; set; } = false;
    /// <summary>How many emails to send per SMTP session before pausing.</summary>
    public int    BatchSize            { get; set; } = 50;
    /// <summary>Milliseconds to wait between batches to respect hosting rate limits.</summary>
    public int    BatchDelayMs         { get; set; } = 2000;
}

public class SmtpEmailSender(IOptions<EmailSettings> opts, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly EmailSettings _settings = opts.Value;

    // ── Single email (transactional) ────────────────────────────────────────
    public async Task SendAsync(string to, string subject, string htmlBody)
    {
        if (string.IsNullOrWhiteSpace(_settings.Host))
        {
            logger.LogWarning("Email not configured — skipping send to {To} / subject: {Subject}", to, subject);
            return;
        }

        var message = BuildMessage(to, subject, htmlBody);

        try
        {
            using var client = CreateClient();
            await client.ConnectAsync(_settings.Host, _settings.Port, SecureSocketOptions.Auto);
            await client.AuthenticateAsync(_settings.User, _settings.Password);
            await client.SendAsync(new SmtpSendRequest(message));
            await client.DisconnectAsync(quit: true);
            logger.LogInformation("Email sent to {To} — {Subject}", to, subject);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Failed to send email to {To} — {Subject} (host={Host}, port={Port}, user={User})",
                to, subject, _settings.Host, _settings.Port, _settings.User);
            throw;
        }
    }

    // ── Bulk email — one SMTP connection per batch ──────────────────────────
    public async Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(
        IEnumerable<BulkEmailMessage> messages,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.Host))
        {
            logger.LogWarning("Email not configured — skipping bulk send");
            return [];
        }

        var list    = messages.ToList();
        var results = new List<BulkEmailResult>(list.Count);
        int total   = list.Count;

        logger.LogInformation("Bulk email: {Total} messages, batch size {Size}, delay {Delay}ms",
            total, _settings.BatchSize, _settings.BatchDelayMs);

        foreach (var batch in list.Chunk(_settings.BatchSize))
        {
            ct.ThrowIfCancellationRequested();

            using var client = CreateClient();
            try
            {
                await client.ConnectAsync(_settings.Host, _settings.Port, SecureSocketOptions.Auto, ct);
                await client.AuthenticateAsync(_settings.User, _settings.Password, ct);

                foreach (var msg in batch)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        await client.SendAsync(new SmtpSendRequest(BuildMessage(msg.To, msg.Subject, msg.HtmlBody, msg.UnsubscribeUrl)), ct);
                        results.Add(new BulkEmailResult(msg.To, Success: true, Error: null));
                    }
                    catch (Exception ex)
                    {
                        results.Add(new BulkEmailResult(msg.To, Success: false, Error: ex.Message));
                        logger.LogError(ex, "Bulk send failed for {To}", msg.To);
                    }
                }

                await client.DisconnectAsync(quit: true, ct);
            }
            catch (Exception ex)
            {
                // Whole batch connection failed — mark remaining unsent messages as failed
                var sent = results.Count;
                foreach (var msg in batch.Skip(results.Count - (sent - sent % _settings.BatchSize)))
                    results.Add(new BulkEmailResult(msg.To, Success: false, Error: ex.Message));

                logger.LogError(ex, "Bulk send: SMTP connection failed for batch");
            }

            var batchSent   = results.Count(r => r.Success);
            var batchFailed = results.Count(r => !r.Success);
            logger.LogInformation("Bulk email progress: {Sent}/{Total} sent, {Failed} failed",
                batchSent, total, batchFailed);

            if (_settings.BatchDelayMs > 0 && results.Count < total)
                await Task.Delay(_settings.BatchDelayMs, ct);
        }

        return results;
    }

    // ── Helpers ─────────────────────────────────────────────────────────────
    private MimeMessage BuildMessage(string to, string subject, string htmlBody, string? unsubscribeUrl = null)
    {
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(_settings.FromName, _settings.From));
        msg.To.Add(MailboxAddress.Parse(to));
        msg.Subject = subject;
        msg.Body    = new TextPart("html") { Text = htmlBody };

        if (!string.IsNullOrWhiteSpace(unsubscribeUrl))
        {
            // RFC 8058 one-click unsubscribe — required by Gmail/Yahoo for bulk senders.
            msg.Headers.Add("List-Unsubscribe", $"<{unsubscribeUrl}>");
            msg.Headers.Add("List-Unsubscribe-Post", "List-Unsubscribe=One-Click");
        }

        return msg;
    }

    private SmtpClient CreateClient()
    {
        var client = new SmtpClient();
        if (_settings.AcceptAnyCertificate)
            client.ServerCertificateValidationCallback =
                (object s, X509Certificate? c, X509Chain? h, SslPolicyErrors e) => true;
        return client;
    }
}
