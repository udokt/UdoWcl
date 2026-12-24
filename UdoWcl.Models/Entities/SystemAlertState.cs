namespace UdoWcl.Models.Entities;

/// <summary>
/// Persisted state of one platform health check (e.g. the SMS provider), so alert emails
/// are throttled and survive restarts: one "problem" email, periodic reminders while it
/// lasts, and one "recovered" email. Ops-only; not company-scoped.
/// </summary>
public class SystemAlertState
{
    /// <summary>Check identifier, e.g. <c>sms-api</c>, <c>sms-delivery</c>, <c>sms-balance</c>.</summary>
    public string Key { get; set; } = null!;

    /// <summary>When monitoring of this check started (first row creation).</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? LastCheckedAt { get; set; }

    /// <summary>When the current problem was first observed. Null while healthy.</summary>
    public DateTime? ProblemSince { get; set; }

    /// <summary>Latest description of the current problem.</summary>
    public string? Detail { get; set; }

    /// <summary>When the "problem" email was sent. Non-null means an alert is open.</summary>
    public DateTime? AlertSentAt { get; set; }

    /// <summary>When the last problem/reminder email was sent.</summary>
    public DateTime? LastNotifiedAt { get; set; }

    /// <summary>
    /// Check-specific heartbeat. For <c>sms-delivery</c>: the last time the delivery-report
    /// poll received at least one "delivered" report from the provider.
    /// </summary>
    public DateTime? LastHealthySignalAt { get; set; }
}
