using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace UdoWcl.Models.Qivos;

[Table("transactions", Schema = "qivos")]
public class QivosTransaction
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("id")]
    public int Id { get; set; }

    [Column("loyaltymemberid")]
    public int? LoyaltyMemberId { get; set; }

    [Column("member_qid")]
    public Guid MemberQid { get; set; }

    [Column("scandate")]
    public DateTime ScanDate { get; set; }

    [Column("invoicedate")]
    public DateTime? InvoiceDate { get; set; }

    [Column("scan_invoice_id")]
    public string? ScanInvoiceId { get; set; }

    [Column("cashamount", TypeName = "numeric(12,2)")]
    public decimal? CashAmount { get; set; }

    [Column("grandtotal", TypeName = "numeric(12,2)")]
    public decimal? GrandTotal { get; set; }

    [MaxLength(20)]
    [Column("storecode")]
    public string? StoreCode { get; set; }

    [Column("transactionstore")]
    public string? TransactionStore { get; set; }

    [MaxLength(100)]
    [Column("fuel_code")]
    public string? FuelCode { get; set; }

    [Column("qrcode_url")]
    public string? QrCodeUrl { get; set; }

    [JsonIgnore]
    [ForeignKey(nameof(MemberQid))]
    public QivosMember Member { get; set; } = null!;
}
