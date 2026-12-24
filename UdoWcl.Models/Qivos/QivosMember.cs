using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace UdoWcl.Models.Qivos;

[Table("members", Schema = "qivos")]
public class QivosMember
{
    [Key]
    [Column("member_qid")]
    public Guid MemberQid { get; set; }

    [MaxLength(100)]
    [Column("firstname")]
    public string? FirstName { get; set; }

    [MaxLength(100)]
    [Column("lastname")]
    public string? LastName { get; set; }

    [MaxLength(20)]
    [Column("gender")]
    public string? Gender { get; set; }

    [MaxLength(20)]
    [Column("telephonenumber")]
    public string? TelephoneNumber { get; set; }

    [MaxLength(255)]
    [Column("email")]
    public string? Email { get; set; }

    [MaxLength(50)]
    [Column("cardnumber")]
    public string? CardNumber { get; set; }

    [Column("dateofbirth")]
    public DateOnly? DateOfBirth { get; set; }

    [MaxLength(100)]
    [Column("city")]
    public string? City { get; set; }

    [MaxLength(100)]
    [Column("region")]
    public string? Region { get; set; }

    [Column("registrationdate")]
    public DateOnly? RegistrationDate { get; set; }

    [MaxLength(100)]
    [Column("registrationstore")]
    public string? RegistrationStore { get; set; }

    [MaxLength(100)]
    [Column("membercategory")]
    public string? MemberCategory { get; set; }

    [Column("pointbalance")]
    public int? PointBalance { get; set; }

    [Column("lifetimepoints")]
    public int? LifetimePoints { get; set; }

    [MaxLength(10)]
    [Column("smsoptout")]
    public string? SmsOptOut { get; set; }

    [Column("smsoptoutdate")]
    public DateTime? SmsOptOutDate { get; set; }

    [MaxLength(10)]
    [Column("viberoptout")]
    public string? ViberOptOut { get; set; }

    [Column("viberoptoutdate")]
    public DateTime? ViberOptOutDate { get; set; }

    [MaxLength(10)]
    [Column("emailoptout")]
    public string? EmailOptOut { get; set; }

    [Column("emailoptoutdate")]
    public DateTime? EmailOptOutDate { get; set; }

    public ICollection<QivosCoupon> Coupons { get; set; } = [];
    public ICollection<QivosTransaction> Transactions { get; set; } = [];
}
