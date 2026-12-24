namespace UdoWcl.Models.Entities;

/// <summary>Kind of member-facing content an interaction was recorded against.</summary>
public enum ContentInteractionType
{
    Promotion = 0,
    SpecialOffer = 1
}

/// <summary>Funnel event captured for a content card.</summary>
public enum ContentInteractionEventType
{
    /// <summary>The card was shown to the member (e.g. scrolled into view on the Home carousel).</summary>
    Impression = 0,
    /// <summary>The member tapped the card / opened its detail view.</summary>
    Click = 1,
    /// <summary>The member explicitly dismissed the card without acting on it.</summary>
    Dismiss = 2
}

/// <summary>
/// Append-only funnel event for in-app content (<see cref="Promotion"/> and
/// <see cref="SpecialOffer"/> discovery cards): Impression, Click, or Dismiss.
/// <para>
/// This table is deliberately narrow. It is NOT where a conversion/redemption fact lives —
/// that would create a second source of truth alongside data that is already authoritative
/// elsewhere: a <see cref="Redemption"/> row for reward taps, or a <see cref="SpecialOfferCoupon"/>
/// Issued/Used status for special offers. Effectiveness reporting joins these interaction rows
/// to those existing records; it never stores its own "Conversion" event type here.
/// </para>
/// <para>Rows are never updated. Write them exclusively through <c>IContentInteractionService</c>.</para>
/// </summary>
public class ContentInteraction
{
    public long Id { get; set; }
    public int CompanyId { get; set; }
    public int MemberId { get; set; }

    public ContentInteractionType ContentType { get; set; }

    /// <summary>FK value into Promotions.Id or SpecialOffers.Id, depending on <see cref="ContentType"/>.</summary>
    public int ContentId { get; set; }

    public ContentInteractionEventType EventType { get; set; }

    /// <summary>Store context for a special-offer discovery card. Null for promotions.</summary>
    public int? StoreId { get; set; }

    /// <summary>
    /// When the interaction happened on the device. Client-supplied but clamped server-side
    /// (rejects future timestamps and values older than a small retention window) so an
    /// out-of-sync device clock cannot corrupt the funnel timeline.
    /// </summary>
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    /// <summary>Server receive time, always trustworthy even when <see cref="OccurredAt"/> is client-supplied.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Member Member { get; set; } = null!;
}
