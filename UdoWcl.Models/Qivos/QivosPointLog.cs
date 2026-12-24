using System.ComponentModel.DataAnnotations.Schema;

namespace UdoWcl.Models.Qivos;

[Table("pointlog", Schema = "qivos")]
public class QivosPointLog
{
    [Column("loyaltymemberid")]
    public int? LoyaltyMemberId { get; set; }

    [Column("member_qid")]
    public Guid MemberQid { get; set; }

    [Column("logdate")]
    public DateTime LogDate { get; set; }

    [Column("points")]
    public int Points { get; set; }

    [Column("pointsource", TypeName = "varchar(100)")]
    public string? PointSource { get; set; }

    [Column("expirationdate")]
    public DateOnly? ExpirationDate { get; set; }

    [Column("expiredpoints")]
    public int? ExpiredPoints { get; set; }

    [Column("expireddate")]
    public DateTime? ExpiredDate { get; set; }

    [Column("remarks")]
    public string? Remarks { get; set; }

    [Column("invoicenumber")]
    public string? InvoiceNumber { get; set; }

    [Column("invoicedate")]
    public DateTime? InvoiceDate { get; set; }

    [Column("storecode", TypeName = "varchar(50)")]
    public string? StoreCode { get; set; }

    [Column("transactionstore")]
    public string? TransactionStore { get; set; }


}
