namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Why a member refresh did not produce a new session.
/// <see cref="Rejected"/> is a definite auth rejection (401/403) and is the only
/// reason to drop the local session. <see cref="Transient"/> means the refresh
/// token's status is unknown (timeout, DNS, 5xx) and must be retried later.
/// </summary>
public enum RefreshFailureKind
{
    Rejected,
    Transient
}

/// <summary>
/// Result of a member refresh call. Success and failure are mutually exclusive.
/// </summary>
public sealed record RefreshOutcome(MemberAuthResult? Result, RefreshFailureKind? Failure)
{
    public bool IsSuccess => Result is not null && !string.IsNullOrWhiteSpace(Result.Token);

    public static RefreshOutcome Succeeded(MemberAuthResult result) => new(result, null);

    public static RefreshOutcome Failed(RefreshFailureKind kind) => new(null, kind);
}
