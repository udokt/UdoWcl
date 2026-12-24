namespace UdoWcl.ApiService.Services;

/// <summary>
/// Per-number outcome of a bulk SMS submit.
/// Accepted = provider queued the message;
/// Rejected = provider refused that number;
/// SendFailed = the HTTP/API call itself failed before the provider could queue anything
/// (safe to retry — do not treat as a number reject);
/// Unknown = the request may have reached the provider but its answer was lost or unreadable
/// (timeout, dropped connection, unparseable 2xx body). Must NOT be retried: the provider has
/// no idempotency key, so a retry could deliver (and charge for) the message twice.
/// </summary>
public enum SmsBulkOutcome
{
    Accepted,
    Rejected,
    SendFailed,
    Unknown
}

public record SmsBulkResult(
    string Mobile,
    string? SmsId,
    SmsBulkOutcome Outcome = SmsBulkOutcome.Accepted,
    string? Error = null);

/// <summary>One changed SMS delivery report from easysms.gr <c>api/status/get</c>.</summary>
public record SmsDeliveryReport(string SmsId, string Status);

/// <summary>
/// Classifies a pre-flight (balance/credentials) check outcome so callers can react
/// distinctly to configuration problems that would otherwise fail a whole bulk send.
/// </summary>
public enum SmsPreflightError
{
    /// <summary>No error — the account is reachable and authorized.</summary>
    None,

    /// <summary>Provider returned a credentials error (invalid key or IP not whitelisted).</summary>
    CredentialsOrIp,

    /// <summary>Any other provider/transport failure while checking the account.</summary>
    ProviderError
}

/// <summary>Result of a zero-cost account pre-flight check (<c>api/me/balance</c>).</summary>
public record SmsBalanceResult(
    bool Ok,
    decimal Balance,
    SmsPreflightError Error = SmsPreflightError.None,
    string? Message = null);

/// <summary>
/// Optional capability, implemented alongside <see cref="ISmsSender"/> by providers that
/// expose an account balance endpoint. Kept separate from <see cref="ISmsSender"/> so the
/// core send contract (used by OTP/birthday flows) stays unchanged.
/// </summary>
public interface ISmsBalanceChecker
{
    /// <summary>
    /// Performs a zero-cost pre-flight against the provider account. Confirms the API key
    /// and IP whitelisting are valid (a credentials error surfaces as
    /// <see cref="SmsPreflightError.CredentialsOrIp"/>) and returns the remaining balance.
    /// Sends no messages.
    /// </summary>
    Task<SmsBalanceResult> GetBalanceAsync();
}

public interface ISmsSender
{
    /// <summary>Sends an SMS. Returns true if the provider accepted the message, false on failure.</summary>
    Task<bool> SendAsync(string toMobileNumber, string message);

    /// <summary>
    /// Sends a single SMS and also returns the provider-assigned smsId (when the send succeeds),
    /// so the caller can correlate this specific message with a later delivery report
    /// (see <see cref="GetChangedDeliveryReportsAsync"/>). Used where provider-side delivery
    /// proof matters (e.g. redemption OTP confirmations for the tax audit trail).
    /// </summary>
    Task<(bool success, string? smsId)> SendTrackedAsync(string toMobileNumber, string message);

    /// <summary>
    /// Send the same message to multiple recipients using the easysms.gr bulk endpoint.
    /// Handles chunking internally. Returns one <see cref="SmsBulkResult"/> per requested number.
    /// </summary>
    Task<IReadOnlyList<SmsBulkResult>> SendBulkAsync(IEnumerable<string> toMobileNumbers, string message);

    /// <summary>
    /// Fetch SMS statuses that changed since the previous successful call.
    /// EasySMS advances this cursor on each successful <c>api/status/get</c> call,
    /// so callers must persist the result before polling again.
    /// </summary>
    Task<IReadOnlyList<SmsDeliveryReport>> GetChangedDeliveryReportsAsync();
}
