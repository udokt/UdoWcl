using System.Net;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Jobs;

/// <summary>Configuration section <c>Alerts</c>.</summary>
public class AlertOptions
{
    /// <summary>
    /// Alert recipients, separated by <c>;</c> or <c>,</c>. Empty disables the SMS health
    /// monitor (e.g. local development, where EasySMS always refuses the non-whitelisted IP).
    /// </summary>
    public string Emails { get; set; } = string.Empty;

    /// <summary>Email when the EasySMS balance drops below this. 0 disables the balance alert.</summary>
    public decimal SmsLowBalance { get; set; }

    public IReadOnlyList<string> GetRecipients() =>
        Emails.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public static class SmsHealthKeys
{
    /// <summary>EasySMS unreachable or refusing requests (HTTP 5xx, credentials/IP, no balance).</summary>
    public const string Api = "sms-api";

    /// <summary>EasySMS accepts messages but none are confirmed delivered.</summary>
    public const string Delivery = "sms-delivery";

    /// <summary>EasySMS balance below the configured threshold.</summary>
    public const string Balance = "sms-balance";
}

/// <summary>
/// Every 10 minutes checks that EasySMS is usable and emails <see cref="AlertOptions.Emails"/>
/// when it is not:
/// <list type="bullet">
/// <item><b>sms-api</b> — the zero-cost <c>me/balance</c> call fails (outage, credentials/IP).</item>
/// <item><b>sms-delivery</b> — at least <see cref="MinSendsForDeliveryCheck"/> SMS (campaign or OTP)
/// were accepted 30 min – 3 h ago and the delivery-report poll has received no "delivered"
/// report since the first of them (the 2026-12-09 failure mode: everything stuck at "Sent").</item>
/// <item><b>sms-balance</b> — balance below <see cref="AlertOptions.SmsLowBalance"/>.</item>
/// </list>
/// One email when a problem starts, a reminder while it lasts, one when it recovers.
/// State lives in <see cref="SystemAlertState"/> so restarts never resend.
/// </summary>
public class SmsHealthMonitorJob(
    AppDbContext db,
    ISmsBalanceChecker balanceChecker,
    IEmailSender emailSender,
    IOptions<AlertOptions> options,
    ILogger<SmsHealthMonitorJob> logger)
{
    public const int MinSendsForDeliveryCheck = 3;
    public static readonly TimeSpan DeliveryGrace = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DeliveryLookback = TimeSpan.FromHours(3);
    /// <summary>An outage must last this long before emailing, so a single blip stays quiet.</summary>
    public static readonly TimeSpan ApiPersistence = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan ProblemReminder = TimeSpan.FromHours(6);
    public static readonly TimeSpan BalanceReminder = TimeSpan.FromHours(24);

    private enum Health { Unknown, Healthy, Problem }

    private sealed record CheckResult(Health Health, string? Detail = null)
    {
        public static readonly CheckResult Unknown = new(Health.Unknown);
        public static readonly CheckResult Healthy = new(Health.Healthy);
        public static CheckResult Problem(string detail) => new(Health.Problem, detail);
    }

    [DisableConcurrentExecution(timeoutInSeconds: 9 * 60)]
    public Task RunAsync() => RunAtAsync(DateTime.UtcNow);

    public async Task RunAtAsync(DateTime nowUtc)
    {
        var recipients = options.Value.GetRecipients();
        if (recipients.Count == 0)
        {
            logger.LogDebug("SmsHealthMonitorJob: Alerts:Emails not configured — monitor disabled");
            return;
        }

        var states = await db.SystemAlertStates
            .Where(s => s.Key == SmsHealthKeys.Api || s.Key == SmsHealthKeys.Delivery || s.Key == SmsHealthKeys.Balance)
            .ToDictionaryAsync(s => s.Key);

        SystemAlertState GetState(string key)
        {
            if (!states.TryGetValue(key, out var state))
            {
                state = new SystemAlertState { Key = key, CreatedAt = nowUtc };
                db.SystemAlertStates.Add(state);
                states[key] = state;
            }
            return state;
        }

        var balance = await balanceChecker.GetBalanceAsync();

        var apiState = GetState(SmsHealthKeys.Api);
        var apiCheck = balance.Ok
            ? CheckResult.Healthy
            : CheckResult.Problem(DescribeApiError(balance));
        await ApplyAsync(apiState, apiCheck, nowUtc, ApiPersistence, ProblemReminder, recipients);

        var deliveryState = GetState(SmsHealthKeys.Delivery);
        var deliveryCheck = await CheckDeliveryAsync(deliveryState, nowUtc);
        await ApplyAsync(deliveryState, deliveryCheck, nowUtc, TimeSpan.Zero, ProblemReminder, recipients);

        var threshold = options.Value.SmsLowBalance;
        if (threshold > 0)
        {
            var balanceState = GetState(SmsHealthKeys.Balance);
            var balanceCheck = !balance.Ok
                ? CheckResult.Unknown
                : balance.Balance < threshold
                    ? CheckResult.Problem($"Υπόλοιπο EasySMS: {balance.Balance:0.##} (όριο ειδοποίησης {threshold:0.##}).")
                    : CheckResult.Healthy;
            await ApplyAsync(balanceState, balanceCheck, nowUtc, TimeSpan.Zero, BalanceReminder, recipients);
        }

        await db.SaveChangesAsync();
    }

    private async Task<CheckResult> CheckDeliveryAsync(SystemAlertState state, DateTime nowUtc)
    {
        // Only judge messages sent after monitoring started, so the first run after a deploy
        // cannot raise an alert for messages whose delivery reports were never polled.
        var from = state.CreatedAt > nowUtc - DeliveryLookback ? state.CreatedAt : nowUtc - DeliveryLookback;
        var to = nowUtc - DeliveryGrace;
        var signal = state.LastHealthySignalAt;

        if (from < to)
        {
            var campaignSends = db.NotificationLogs
                .Where(n => n.Channel == "Sms" && n.Status == "Sent" && n.ProviderMessageId != null
                         && n.SentAt != null && n.SentAt >= from && n.SentAt <= to)
                .Select(n => n.SentAt!.Value);
            var otpSends = db.OtpRequests
                .Where(o => o.ProviderMessageId != null && o.CreatedAt >= from && o.CreatedAt <= to)
                .Select(o => o.CreatedAt);

            var campaignCount = await campaignSends.CountAsync();
            var otpCount = await otpSends.CountAsync();
            var count = campaignCount + otpCount;

            if (count >= MinSendsForDeliveryCheck)
            {
                var firstCampaign = campaignCount > 0 ? await campaignSends.MinAsync() : DateTime.MaxValue;
                var firstOtp = otpCount > 0 ? await otpSends.MinAsync() : DateTime.MaxValue;
                var firstSend = firstCampaign < firstOtp ? firstCampaign : firstOtp;

                if (signal is null || signal < firstSend)
                    return CheckResult.Problem(
                        $"{count} SMS ({campaignCount} καμπάνιας, {otpCount} OTP) έγιναν δεκτά από το EasySMS " +
                        $"από τις {FormatAthens(firstSend)} και κανένα δεν έχει επιβεβαιωθεί ως παραδοθέν. " +
                        "Παραμένουν σε κατάσταση «Sent» — δεν φτάνουν στα κινητά.");

                return CheckResult.Healthy;
            }
        }

        // Too few recent sends to judge; a fresh "delivered" report still proves recovery.
        if (state.ProblemSince is not null && signal is not null && signal > state.ProblemSince)
            return CheckResult.Healthy;

        return CheckResult.Unknown;
    }

    private async Task ApplyAsync(
        SystemAlertState state, CheckResult check, DateTime nowUtc,
        TimeSpan persistence, TimeSpan reminder, IReadOnlyList<string> recipients)
    {
        state.LastCheckedAt = nowUtc;

        switch (check.Health)
        {
            case Health.Problem:
                state.ProblemSince ??= nowUtc;
                state.Detail = Truncate(check.Detail, 1000);

                if (state.AlertSentAt is null)
                {
                    if (nowUtc - state.ProblemSince.Value < persistence)
                        return;

                    if (await NotifyAsync(recipients, ProblemSubject(state.Key), ProblemBody(state, nowUtc, reminder: false)))
                    {
                        state.AlertSentAt = nowUtc;
                        state.LastNotifiedAt = nowUtc;
                    }
                }
                else if (state.LastNotifiedAt is null || nowUtc - state.LastNotifiedAt.Value >= reminder)
                {
                    if (await NotifyAsync(recipients, "Υπενθύμιση: " + ProblemSubject(state.Key), ProblemBody(state, nowUtc, reminder: true)))
                        state.LastNotifiedAt = nowUtc;
                }
                break;

            case Health.Healthy:
                if (state.AlertSentAt is not null
                    && !await NotifyAsync(recipients, RecoverySubject(state.Key), RecoveryBody(state, nowUtc)))
                    return; // keep the alert open so the recovery email is retried next run

                if (state.ProblemSince is not null)
                    logger.LogInformation("SmsHealthMonitorJob: {Key} healthy again (problem since {Since:u})",
                        state.Key, state.ProblemSince);

                state.ProblemSince = null;
                state.Detail = null;
                state.AlertSentAt = null;
                state.LastNotifiedAt = null;
                break;
        }
    }

    private async Task<bool> NotifyAsync(IReadOnlyList<string> recipients, string subject, string htmlBody)
    {
        var anySent = false;
        foreach (var to in recipients)
        {
            try
            {
                await emailSender.SendAsync(to, subject, htmlBody);
                anySent = true;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "SmsHealthMonitorJob: failed to email alert to {To}", to);
            }
        }

        logger.LogWarning("SmsHealthMonitorJob: alert email \"{Subject}\" sent={Sent}", subject, anySent);
        return anySent;
    }

    private static string DescribeApiError(SmsBalanceResult balance) => balance.Error switch
    {
        SmsPreflightError.CredentialsOrIp =>
            "Το EasySMS απορρίπτει τα αιτήματα (κλειδί API ή IP whitelist). " + balance.Message,
        _ => "Το EasySMS δεν απαντά σωστά. " + balance.Message
    };

    private static string ProblemSubject(string key) => key switch
    {
        SmsHealthKeys.Api => "⚠️ EasySMS μη διαθέσιμο — δεν αποστέλλονται SMS",
        SmsHealthKeys.Delivery => "⚠️ EasySMS: τα SMS δεν παραδίδονται",
        SmsHealthKeys.Balance => "⚠️ EasySMS: χαμηλό υπόλοιπο",
        _ => "⚠️ EasySMS: πρόβλημα"
    };

    private static string RecoverySubject(string key) => key switch
    {
        SmsHealthKeys.Api => "✅ EasySMS διαθέσιμο ξανά",
        SmsHealthKeys.Delivery => "✅ EasySMS: τα SMS παραδίδονται ξανά",
        SmsHealthKeys.Balance => "✅ EasySMS: το υπόλοιπο ανανεώθηκε",
        _ => "✅ EasySMS: το πρόβλημα λύθηκε"
    };

    private static string ProblemBody(SystemAlertState state, DateTime nowUtc, bool reminder)
    {
        var advice = state.Key == SmsHealthKeys.Balance
            ? "Ανανεώστε το υπόλοιπο στο EasySMS πριν τελειώσει, αλλιώς σταματούν τα OTP και οι καμπάνιες."
            : "Όσο διαρκεί, οι κωδικοί OTP εγγραφής/σύνδεσης και τα SMS καμπανιών δεν φτάνουν στα μέλη. " +
              "Μην στείλετε καμπάνια SMS και επικοινωνήστε με το EasySMS.";

        return $"""
            <p><b>{WebUtility.HtmlEncode(ProblemSubject(state.Key))}</b>{(reminder ? " (εξακολουθεί)" : "")}</p>
            <p>{WebUtility.HtmlEncode(state.Detail ?? "")}</p>
            <p>Από: {FormatAthens(state.ProblemSince ?? nowUtc)} — Έλεγχος: {FormatAthens(nowUtc)}</p>
            <p>{WebUtility.HtmlEncode(advice)}</p>
            <p>Θα λάβετε νέο email όταν αποκατασταθεί.</p>
            """;
    }

    private static string RecoveryBody(SystemAlertState state, DateTime nowUtc)
    {
        var since = state.ProblemSince ?? nowUtc;
        var duration = nowUtc - since;
        return $"""
            <p><b>{WebUtility.HtmlEncode(RecoverySubject(state.Key))}</b></p>
            <p>Το πρόβλημα που ξεκίνησε στις {FormatAthens(since)} λύθηκε στις {FormatAthens(nowUtc)}
            (διάρκεια {(int)duration.TotalHours} ώρ. {duration.Minutes} λεπτ.).</p>
            <p>Τελευταία περιγραφή: {WebUtility.HtmlEncode(state.Detail ?? "-")}</p>
            """;
    }

    private static string FormatAthens(DateTime utc) =>
        ReceiptTime.ToAthensLocal(utc).ToString("dd/MM/yyyy HH:mm");

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
