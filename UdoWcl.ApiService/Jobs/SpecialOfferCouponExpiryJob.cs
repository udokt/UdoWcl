using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Marks issued special-offer coupons as Expired once the offer window has ended
/// (<c>ExpiresAt</c> is the offer <c>ValidTo</c> snapshotted at issue).
///
/// This job is housekeeping only: the engine already treats an expired coupon as dead when
/// deciding whether a cycle is open, so correctness does not depend on it running. It keeps
/// POS/app listings and reporting clean and stops stale rows accumulating.
/// Runs hourly.
/// </summary>
public class SpecialOfferCouponExpiryJob(AppDbContext db, ILogger<SpecialOfferCouponExpiryJob> logger)
{
    public async Task RunAsync()
    {
        var now = DateTime.UtcNow;

        var due = await db.SpecialOfferCoupons
            .Include(c => c.Offer)
            .Where(c => c.Status == "Issued"
                     && ((c.ExpiresAt != null && c.ExpiresAt <= now)
                      || (c.Offer.ValidTo != null && c.Offer.ValidTo < now)))
            .ToListAsync();

        if (due.Count == 0)
        {
            logger.LogInformation("SpecialOfferCouponExpiryJob: nothing to expire");
            return;
        }

        foreach (var coupon in due)
            coupon.Status = "Expired";

        await db.SaveChangesAsync();

        logger.LogInformation("SpecialOfferCouponExpiryJob: expired {Count} coupon(s)", due.Count);
    }
}
