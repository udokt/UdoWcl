using System.ComponentModel.DataAnnotations;

namespace UdoWcl.Web.Models;

// ── Response DTOs (mirrors API) ───────────────────────────────────────────────

public class StoreDto
{
    public int Id { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string VatNumber { get; set; } = string.Empty;
    public string ZipCode { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? OwnerFirstName { get; set; }
    public string? OwnerLastName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public bool IsActive { get; set; }
    public List<TaxMachineDto> TaxMachines { get; set; } = [];
    public List<StoreGroupDto>? Groups { get; set; }
}

public class StoreGroupDto
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public int StoreCount { get; set; }
}

public class TaxMachineDto
{
    public string SerialNumber { get; set; } = string.Empty;
    public int StoreId { get; set; }
    public string? StoreName { get; set; }
    public bool IsActive { get; set; }
}

public class TaxMachinesDialogModel
{
    public int StoreId { get; set; }
    public string StoreName { get; set; } = string.Empty;
    public List<TaxMachineDto> TaxMachines { get; set; } = [];
    // Tracks originals so the page can diff adds/removes
    public List<string> OriginalSerials { get; set; } = [];
}

public class StoreFuelCodesDialogModel
{
    public int CompanyId { get; set; }
    public int StoreId { get; set; }
    public string StoreName { get; set; } = string.Empty;
}

public class StoreGroupDialogModel
{
    public int CompanyId { get; set; }
    public int StoreId { get; set; }
    public string StoreName { get; set; } = string.Empty;
    public List<StoreGroupDto>? CurrentGroups { get; set; }
}

public class StoreFormModel
{
    // UI-only: switches the shared store dialog between "new" and "edit" wording.
    public bool IsNew { get; set; }

    [Required(ErrorMessage = "Business name is required")]
    public string BusinessName { get; set; } = string.Empty;

    [Required(ErrorMessage = "VAT number is required")]
    [RegularExpression(@"^\d{9}$", ErrorMessage = "Must be 9 digits")]
    public string VatNumber { get; set; } = string.Empty;

    [Required(ErrorMessage = "ZIP code is required")]
    [RegularExpression(@"^\d{5}$", ErrorMessage = "Must be 5 digits")]
    public string ZipCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Address is required")]
    public string Address { get; set; } = string.Empty;

    [Required(ErrorMessage = "City is required")]
    public string City { get; set; } = string.Empty;

    [Required(ErrorMessage = "Region is required")]
    public string Region { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone is required")]
    [RegularExpression(@"^\d{10}$", ErrorMessage = "Must be 10 digits")]
    public string Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email")]
    public string Email { get; set; } = string.Empty;

    public string? Description { get; set; }
    public string? OwnerFirstName { get; set; }
    public string? OwnerLastName { get; set; }

    // Stored as strings so FluentTextField always uses a dot regardless of server locale
    public string? LatitudeText { get; set; }
    public string? LongitudeText { get; set; }

    public double? Latitude
        => double.TryParse(LatitudeText, System.Globalization.NumberStyles.Float,
               System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    public double? Longitude
        => double.TryParse(LongitudeText, System.Globalization.NumberStyles.Float,
               System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    public static StoreFormModel FromDto(StoreDto dto) => new()
    {
        BusinessName  = dto.BusinessName,
        VatNumber     = dto.VatNumber,
        ZipCode       = dto.ZipCode,
        Address       = dto.Address,
        City          = dto.City,
        Region        = dto.Region,
        Phone         = dto.Phone,
        Email         = dto.Email,
        Description   = dto.Description,
        OwnerFirstName = dto.OwnerFirstName,
        OwnerLastName  = dto.OwnerLastName,
        LatitudeText  = dto.Latitude?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        LongitudeText = dto.Longitude?.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };
}

public class StoreStatsDto
{
    public int StoreId { get; set; }
    public int MembersRegistered { get; set; }
    public int TotalTransactions { get; set; }
    public int TotalPointsAwarded { get; set; }
    public int RewardsRedeemed { get; set; }
    // Null when the API predates the field — treat as "unknown", never as zero.
    public int? TaxMachineCount { get; set; }
}

public class ApiResponse<T>
{
    public bool Success { get; set; }
    public T? Data { get; set; }
    public string? ErrorMessage { get; set; }
}

public class MemberDto
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Mobile { get; set; } = string.Empty;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}
