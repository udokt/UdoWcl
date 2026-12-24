namespace UdoWcl.Models.Entities;

public class PendingReceipt
{
    public int Id { get; set; }
    public string QrUrl { get; set; } = null!;
    public string? TaxMachineSerial { get; set; }
    public int? MemberId { get; set; }
    /// <summary>Pending | Processing | Completed | Failed</summary>
    public string Status { get; set; } = "Pending";
    public int RetryCount { get; set; } = 0;
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; set; }

    public TaxMachine? TaxMachine { get; set; }
    public Member? Member { get; set; }
}
