namespace UdoWcl.ApiService.Services;

/// <param name="UnsubscribeUrl">
/// Marketing mail only: one-click unsubscribe URL, emitted as RFC 8058
/// <c>List-Unsubscribe</c>/<c>List-Unsubscribe-Post</c> headers. Null for transactional mail.
/// </param>
public record BulkEmailMessage(string To, string Subject, string HtmlBody, string? UnsubscribeUrl = null);
public record BulkEmailResult(string To, bool Success, string? Error);

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string htmlBody);

    /// <summary>
    /// Sends multiple emails reusing a single SMTP connection per batch.
    /// Returns a result per message so callers can log success/failure accurately.
    /// </summary>
    Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default);
}
