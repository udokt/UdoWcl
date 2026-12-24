using System.Net;
using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public interface IRedemptionNotificationService
{
    /// <summary>
    /// Emails the tier's configured staff/partner recipients that a tiered coupon redemption
    /// was confirmed via OTP and needs fulfilment. Never throws — a delivery failure must not
    /// affect an already-committed redemption.
    /// </summary>
    Task NotifyTierRedemptionConfirmedAsync(
        RedemptionConfirmation confirmation, RewardType reward, int redemptionId,
        string? couponCode, CancellationToken ct = default);
}

public class RedemptionNotificationService(
    AppDbContext db, IEmailSender emailSender, ILogger<RedemptionNotificationService> logger)
    : IRedemptionNotificationService
{
    public async Task NotifyTierRedemptionConfirmedAsync(
        RedemptionConfirmation confirmation, RewardType reward, int redemptionId,
        string? couponCode, CancellationToken ct = default)
    {
        if (reward.MemberCategoryId is not { } categoryId) return;

        try
        {
            var recipients = await db.TierNotificationRecipients
                .AsNoTracking()
                .Where(r => r.CompanyId == confirmation.CompanyId && r.MemberCategoryId == categoryId)
                .Select(r => r.Email)
                .ToListAsync(ct);
            if (recipients.Count == 0) return;

            var tierName = await db.MemberCategories
                .Where(c => c.Id == categoryId)
                .Select(c => c.Name)
                .FirstOrDefaultAsync(ct);

            var regStoreName = await db.Members
                .AsNoTracking()
                .Where(m => m.Id == confirmation.MemberId && m.CompanyId == confirmation.CompanyId)
                .Select(m => m.RegStore != null ? m.RegStore.BusinessName : null)
                .FirstOrDefaultAsync(ct);

            var subject = $"Νέα εξαργύρωση κουπονιού: {reward.Name}";
            var body = BuildBody(confirmation, reward, tierName, redemptionId, couponCode, regStoreName);

            var results = await emailSender.SendBatchAsync(
                recipients.Select(to => new BulkEmailMessage(to, subject, body)), ct);

            foreach (var failed in results.Where(r => !r.Success))
                logger.LogError("Tier redemption notification failed for {To} (redemption {RedemptionId}): {Error}",
                    failed.To, redemptionId, failed.Error);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Tier redemption notification failed for redemption {RedemptionId}", redemptionId);
        }
    }

    internal static string BuildBody(
        RedemptionConfirmation c, RewardType reward, string? tierName, int redemptionId, string? couponCode,
        string? registrationStoreName = null)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "-");

        var memberName = $"{c.MemberFirstName} {c.MemberLastName}".Trim();
        var confirmedAt = (c.ConfirmedAt ?? DateTime.UtcNow).ToString("dd/MM/yyyy HH:mm") + " UTC";

        return $"""
            <p>Επιβεβαιώθηκε νέα εξαργύρωση κουπονιού που απαιτεί παραγγελία.</p>
            <table cellpadding="4">
              <tr><td><b>Δώρο</b></td><td>{E(reward.Name)}</td></tr>
              <tr><td><b>Κωδικός κουπονιού</b></td><td>{E(couponCode)}</td></tr>
              <tr><td><b>Κατηγορία μέλους</b></td><td>{E(tierName)}</td></tr>
              <tr><td><b>Μέλος</b></td><td>{E(string.IsNullOrEmpty(memberName) ? null : memberName)}</td></tr>
              <tr><td><b>Κινητό</b></td><td>{E(MaskMobile(c.MobileNumber))}</td></tr>
              <tr><td><b>Κατάστημα εγγραφής</b></td><td>{E(registrationStoreName)}</td></tr>
              <tr><td><b>Πόντοι</b></td><td>{reward.PointsCost}</td></tr>
              <tr><td><b>Επιβεβαίωση</b></td><td>{confirmedAt}</td></tr>
              <tr><td><b>Αρ. εξαργύρωσης</b></td><td>{redemptionId}</td></tr>
            </table>
            <p>Μεταβείτε στη σελίδα <b>Εξαργυρώσεις</b> για να δείτε τα στοιχεία και να καταχωρήσετε την παραγγελία.</p>
            """;
    }

    private static string MaskMobile(string? mobile) =>
        string.IsNullOrEmpty(mobile) || mobile.Length < 4
            ? mobile ?? "-"
            : new string('*', mobile.Length - 4) + mobile[^4..];
}
