namespace UdoWcl.Web.Models;

// ── PagedResultModel ─────────────────────────────────────────────────
// Mirrors PagedResult<T> from the API (paged list envelopes).

public class PagedResultModel<T>
{
    public List<T> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

// ── MemberSummaryModel ─────────────────────────────────────────────────
// Mirrors MemberSummaryDto from the API (used in the members list page).

public class MemberSummaryModel
{
    public int Id { get; set; }
    public string MobileNumber { get; set; } = string.Empty;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public int TotalUsablePoints { get; set; }
    public int LifeTimePoints { get; set; }
    public string? CategoryName { get; set; }
    public bool IsActive { get; set; }
    public DateTime RegDate { get; set; }
    public string? RegSource { get; set; }
    public string? StoreName { get; set; }
    public bool IsPendingDeletion { get; set; }
    public DateTime? DeletionScheduledFor { get; set; }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(FirstName) && string.IsNullOrWhiteSpace(LastName)
            ? MobileNumber
            : $"{FirstName} {LastName}".Trim();

    public bool HasName => !string.IsNullOrWhiteSpace(FirstName) || !string.IsNullOrWhiteSpace(LastName);

    public string Initials
    {
        get
        {
            var first = FirstName?.Trim();
            var last = LastName?.Trim();
            if (!string.IsNullOrEmpty(first) && !string.IsNullOrEmpty(last))
                return $"{first[0]}{last[0]}".ToUpperInvariant();
            var single = !string.IsNullOrEmpty(first) ? first : last;
            return string.IsNullOrEmpty(single)
                ? "#"
                : single[..Math.Min(2, single.Length)].ToUpperInvariant();
        }
    }

    /// <summary>Greek mobile 69XXXXXXXX shown as "69X XXX XXXX"; anything else is returned unchanged.</summary>
    public string FormattedMobile =>
        MobileNumber.Length == 10 && MobileNumber.All(char.IsAsciiDigit)
            ? $"{MobileNumber[..3]} {MobileNumber[3..6]} {MobileNumber[6..]}"
            : MobileNumber;
}

// ── MemberDetailModel ──────────────────────────────────────────────────────
// Mirrors MemberDetailDto from the API (used in the member detail page).

public class MemberDetailModel
{
    public int Id { get; set; }
    public string MobileNumber { get; set; } = string.Empty;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public DateTime? BirthDate { get; set; }
    public DateTime RegDate { get; set; }
    public string? RegSource { get; set; }
    public int? RegStoreId { get; set; }
    public string? StoreName { get; set; }
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string? PhysicalCardNumber { get; set; }
    public string? ECardNumber { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? PostCode { get; set; }
    public int TotalUsablePoints { get; set; }
    public int LifeTimePoints { get; set; }
    public int ExpiredPoints { get; set; }
    public bool ConsentSms { get; set; }
    public bool ConsentEmail { get; set; }
    public bool ConsentViber { get; set; }
    public bool IsActive { get; set; }
    public bool BypassDailyReceiptLimit { get; set; }
    public bool IsPendingDeletion { get; set; }
    public DateTime? DeletionScheduledFor { get; set; }
    public Guid? QivosId { get; set; }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(FirstName) && string.IsNullOrWhiteSpace(LastName)
            ? MobileNumber
            : $"{FirstName} {LastName}".Trim();

    public string RegSourceDisplay =>
        StoreName is not null ? StoreName : "Self-registered";
}

// ── ReceiptModel ───────────────────────────────────────────────────────────
// Mirrors ReceiptDto from the API (ScanSource serialised as int by default STJ).

public class ReceiptModel
{
    public string Id { get; set; } = string.Empty;
    public string TaxMachineSerial { get; set; } = string.Empty;
    public string? ProductCategoryName { get; set; }
    public decimal TotalValue { get; set; }
    public double Litres { get; set; }
    public string? FuelCode { get; set; }
    public string? Provider { get; set; }
    public int PointsAwarded { get; set; }
    public string ScannedBy { get; set; } = string.Empty;
    public int ScanSource { get; set; }
    public int StoreId { get; set; }
    public DateTime ReceiptDateTime { get; set; }
    public string? QrUrl { get; set; }

    public string ProviderDisplay => Provider switch
    {
        "aade"       => "AADE",
        "epsilonnet" => "Epsilon",
        "parochos"   => "Parochos",
        "s1ecos"     => "S1",
        "eskap"      => "Eskap",
        _            => Provider ?? "—"
    };

    public string ScanSourceDisplay => ScanSource switch
    {
        0 => "POS Terminal",
        1 => "Android App",
        2 => "iOS App",
        3 => "Web (Operator)",
        4 => "Web (Member)",
        _ => $"Source {ScanSource}"
    };
}

// ── TransactionModel ──────────────────────────────────────────────────────
// Mirrors TransactionDto from the API (covers all point movement kinds).

public class TransactionModel
{
    public int Id { get; set; }
    public string TransactionKind { get; set; } = string.Empty;
    public int Points { get; set; }
    public decimal Value { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }

    public string KindDisplay => TransactionKind switch
    {
        "PointsEarned"     => "Points Earned",
        "PointsRedeemed"   => "Points Redeemed",
        "PointsExpired"    => "Points Expired",
        "BirthdayBonus"    => "Birthday Bonus",
        "WelcomeBonus"     => "Welcome Bonus",
        "Referral"         => "Referral Bonus",
        "ManualAdjustment" => "Manual Adjustment",
        _                  => TransactionKind
    };

    public bool IsCredit => Points > 0;
    public string PointsDisplay => IsCredit ? $"+{Points}" : Points.ToString();

    /// <summary>True when this is an earn transaction with a known expiry date.</summary>
    public bool HasExpiry => Points > 0 && ExpiresAt.HasValue;
}
