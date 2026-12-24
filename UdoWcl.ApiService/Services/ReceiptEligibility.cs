using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Earning gates shared by the live scan (<see cref="ReceiptService.ScanAsync"/>) and the AADE
/// retry job, so a receipt queued because AADE was late is judged by exactly the same rules
/// as one scanned after AADE had it. Each method returns the rejection reason code, or null.
/// Reason codes are part of the public API contract (the mobile app and POS map them to messages).
/// </summary>
public static class ReceiptEligibility
{
    /// <summary>
    /// Daily cap, receipt age and AADE small-receipt cap.
    /// <paramref name="asOfUtc"/> is the moment the member submitted the receipt: "now" for a
    /// live scan, the queue time for a retried one — AADE's delay must not age a receipt out.
    /// </summary>
    public static async Task<string?> CheckLimitsAsync(
        AppDbContext db, int companyId, Member member, ScanResult scan, DateTime asOfUtc)
    {
        var scheme = await db.RewardSchemes
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.IsActive);

        // Daily receipt cap — counted against the receipt's own Greek date, not the scan date.
        if (!member.BypassDailyReceiptLimit && scheme?.MaxReceiptsPerDay is { } cap)
        {
            var (dayStartUtc, nextDayStartUtc) = ReceiptTime.GetAthensDayUtcRange(scan.ReceiptDateTime);

            var dayCount = await db.Receipts.CountAsync(r =>
                r.MemberId == member.Id &&
                r.ReceiptDateTime >= dayStartUtc &&
                r.ReceiptDateTime < nextDayStartUtc);

            if (dayCount >= cap)
                return "DailyReceiptLimitReached";
        }

        var receiptLocalDate = ReceiptTime.GetAthensDate(scan.ReceiptDateTime);

        // Receipt dated too far before the member registered.
        if (scheme?.MaxReceiptAgeDaysBeforeRegistration is { } maxAgeDays)
        {
            var earliestAllowedDate = ReceiptTime.GetAthensDate(member.RegDate).AddDays(-maxAgeDays);
            if (receiptLocalDate < earliestAllowedDate)
                return "ReceiptTooOldForMember";
        }

        // Receipt older than the configured number of Greek calendar days at submission time.
        if (scheme?.MaxReceiptAgeDays is { } maxReceiptAgeDays)
        {
            var earliestAllowed = ReceiptTime.GetAthensDate(asOfUtc).AddDays(-maxReceiptAgeDays);
            if (receiptLocalDate < earliestAllowed)
                return "ReceiptTooOld";
        }

        // AADE-only same-day cap on small receipts, counted against the receipt's own date.
        if (scan.Provider == "aade"
            && scheme?.AadeSmallReceiptMaxPerDay is { } smallCap
            && (decimal)scan.TotalValue < scheme.AadeSmallReceiptThresholdEuro)
        {
            var (dayStartUtc, nextDayStartUtc) = ReceiptTime.GetAthensDayUtcRange(scan.ReceiptDateTime);
            var threshold = scheme.AadeSmallReceiptThresholdEuro;

            var smallCountSameDay = await db.Receipts.CountAsync(r =>
                r.MemberId == member.Id &&
                r.Provider == "aade" &&
                r.TotalValue < threshold &&
                r.ReceiptDateTime >= dayStartUtc &&
                r.ReceiptDateTime < nextDayStartUtc);

            if (smallCountSameDay >= smallCap)
                return "AadeSmallReceiptDailyLimitReached";
        }

        return null;
    }

    /// <summary>
    /// Customer VAT is banned per store (the tax machine's store, not the issuer VAT).
    /// An empty customer VAT (retail, including AADE) is never a ban.
    /// </summary>
    public static async Task<string?> CheckBannedVatAsync(
        AppDbContext db, int companyId, int storeId, string? memberVatNumber)
    {
        if (string.IsNullOrEmpty(memberVatNumber))
            return null;

        var isBanned = await db.BannedVats.AnyAsync(b =>
            b.CompanyId == companyId &&
            b.StoreId == storeId &&
            b.VatNumber == memberVatNumber);

        return isBanned ? "BannedVat" : null;
    }
}
