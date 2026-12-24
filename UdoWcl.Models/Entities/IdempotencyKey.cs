namespace UdoWcl.Models.Entities;

public class IdempotencyKey
{
    public int Id { get; set; }
    public string Scope { get; set; } = null!; // e.g. "Redemption", "ReceiptScan"
    public string Key { get; set; } = null!;   // client-generated idempotency key

    public int? CompanyId { get; set; }
    public int? MemberId { get; set; }

    // Recorded HTTP response for replay
    public int ResponseStatusCode { get; set; }
    public string? ResponsePayload { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
