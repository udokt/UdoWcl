using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace UdoWcl.Models.Qivos;

[Table("coupons", Schema = "qivos")]
public class QivosCoupon
{
    [Key]
    [Column("couponid")]
    public int CouponId { get; set; }

    [Column("member_qid")]
    public Guid MemberQid { get; set; }

    [MaxLength(50)]
    [Column("couponcode")]
    public string CouponCode { get; set; } = null!;

    [Column("couponsettitle")]
    public string? CouponSetTitle { get; set; }

    [Column("coupongivendate")]
    public DateOnly CouponGivenDate { get; set; }

    [Column("couponuseddate")]
    public DateOnly? CouponUsedDate { get; set; }

    [Column("isused")]
    public bool IsUsed { get; set; }

    [JsonIgnore]
    [ForeignKey(nameof(MemberQid))]
    public QivosMember Member { get; set; } = null!;
}
