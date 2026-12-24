using System.Collections.Generic;
using System.Threading.Tasks;
using UdoWcl.ApiService.Services;

namespace UdoWcl.Tests.Fakes;

public class FakeSmsSender : ISmsSender
{
    public List<(string Mobile, string Message)> Sent { get; } = new();

    private readonly bool succeed;

    /// <summary>
    /// Optional per-number outcome override for bulk sends, keyed by mobile number.
    /// When a number is absent the default (based on <c>succeed</c>) is used.
    /// </summary>
    public Dictionary<string, SmsBulkOutcome> BulkOutcomes { get; } = new();

    /// <summary>
    /// When true, <see cref="SendBulkAsync"/> records the submitted numbers in
    /// <see cref="Sent"/> and then throws, simulating a process/DB crash after the
    /// provider has accepted the batch but before the outcome is persisted.
    /// </summary>
    public bool ThrowAfterSubmit { get; set; }

    public FakeSmsSender(bool succeed = true)
    {
        this.succeed = succeed;
    }

    public Task<bool> SendAsync(string toMobileNumber, string message)
    {
        Sent.Add((toMobileNumber, message));
        return Task.FromResult(succeed);
    }

    public Task<(bool success, string? smsId)> SendTrackedAsync(string toMobileNumber, string message)
    {
        Sent.Add((toMobileNumber, message));
        return Task.FromResult<(bool, string?)>((succeed, succeed ? "fake-id" : null));
    }

    public Task<IReadOnlyList<SmsBulkResult>> SendBulkAsync(IEnumerable<string> toMobileNumbers, string message)
    {
        var list = new List<SmsBulkResult>();
        foreach (var m in toMobileNumbers)
        {
            Sent.Add((m, message));
            var outcome = BulkOutcomes.TryGetValue(m, out var o)
                ? o
                : (succeed ? SmsBulkOutcome.Accepted : SmsBulkOutcome.SendFailed);
            list.Add(new SmsBulkResult(
                m,
                outcome == SmsBulkOutcome.Accepted ? "fake-id" : null,
                outcome,
                outcome == SmsBulkOutcome.Accepted ? null : $"fake-{outcome}"));
        }

        if (ThrowAfterSubmit)
            throw new InvalidOperationException("Simulated crash after provider submit");

        return Task.FromResult((IReadOnlyList<SmsBulkResult>)list);
    }

    public Task<IReadOnlyList<SmsDeliveryReport>> GetChangedDeliveryReportsAsync() =>
        Task.FromResult<IReadOnlyList<SmsDeliveryReport>>([]);
}

/// <summary>Test double for the separate <see cref="ISmsBalanceChecker"/> pre-flight capability.</summary>
public class FakeSmsBalanceChecker : ISmsBalanceChecker
{
    private readonly SmsBalanceResult result;

    public int CallCount { get; private set; }

    public FakeSmsBalanceChecker(SmsBalanceResult? result = null)
    {
        this.result = result ?? new SmsBalanceResult(true, 100m);
    }

    public Task<SmsBalanceResult> GetBalanceAsync()
    {
        CallCount++;
        return Task.FromResult(result);
    }
}
