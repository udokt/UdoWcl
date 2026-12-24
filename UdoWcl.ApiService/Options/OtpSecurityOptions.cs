namespace UdoWcl.ApiService.Options;

/// <summary>
/// OTP brute-force protection (audit finding H1). Bound to the <c>OtpSecurity</c> config section.
/// <para>
/// <see cref="Mode"/> = <c>LogOnly</c> counts and logs what would have been blocked without
/// blocking anyone; <c>Enforce</c> invalidates codes after <see cref="MaxAttemptsPerCode"/> wrong
/// guesses, locks the mobile number out and applies the daily SMS cap. Switching mode is a
/// config change only.
/// </para>
/// Wrong/burned codes always answer <c>InvalidOrExpiredOtp</c> and lockouts answer
/// <c>TooManyRequests</c> — both are already localized by published mobile app versions.
/// </summary>
public class OtpSecurityOptions
{
    public const string EnforceMode = "Enforce";

    public string Mode { get; set; } = "LogOnly";

    /// <summary>Wrong guesses allowed per code before it is invalidated.</summary>
    public int MaxAttemptsPerCode { get; set; } = 5;

    /// <summary>Wrong guesses for one mobile (across all its codes) within
    /// <see cref="LockoutWindowMinutes"/> that trigger a lockout. Counting guesses rather than
    /// burned codes stops an attacker from avoiding the lockout by resending before a code burns.</summary>
    public int LockoutFailedAttempts { get; set; } = 15;

    public int LockoutWindowMinutes { get; set; } = 60;

    /// <summary>How long the mobile stays locked after its most recent wrong guess.</summary>
    public int LockoutMinutes { get; set; } = 15;

    /// <summary>OTP SMS per mobile per rolling 24 hours, across all purposes.</summary>
    public int MaxSendsPerDay { get; set; } = 6;

    public bool IsEnforced => string.Equals(Mode, EnforceMode, StringComparison.OrdinalIgnoreCase);
}
