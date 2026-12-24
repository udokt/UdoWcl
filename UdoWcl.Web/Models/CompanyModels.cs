using System.ComponentModel.DataAnnotations;

namespace UdoWcl.Web.Models;

public class CompanyDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string VatNumber { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
    public string? ProgramName { get; set; }
    public bool IsActive { get; set; }
    public int StoreCount { get; set; }
}

public class CompanyFormModel
{
    [Required(ErrorMessage = "Company name is required")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "VAT number is required")]
    public string VatNumber { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone is required")]
    public string Phone { get; set; } = string.Empty;

    public string? LogoUrl { get; set; }
    public string? ProgramName { get; set; }
    public string? PrimaryColour { get; set; }
    public string? SecondaryColour { get; set; }

    public static CompanyFormModel FromDto(CompanyDto dto) => new()
    {
        Name            = dto.Name,
        VatNumber       = dto.VatNumber,
        Email           = dto.Email,
        Phone           = dto.Phone,
        LogoUrl         = dto.LogoUrl,
        ProgramName     = dto.ProgramName
    };
}
