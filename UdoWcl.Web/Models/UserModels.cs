using System.Security.Cryptography;

namespace UdoWcl.Web.Models;

public enum StaffKind { Operator, Cashier }

/// <summary>Operator / cashier account as returned by the API (OperatorDto).</summary>
public record StaffUserDto(
    string Id,
    string Email,
    string? FirstName,
    string? LastName,
    string UserType,
    int? CompanyId,
    int? StoreId,
    string? StoreName,
    bool IsActive)
{
    public string DisplayName
    {
        get
        {
            var name = $"{FirstName} {LastName}".Trim();
            return string.IsNullOrEmpty(name) ? Email : name;
        }
    }

    public string Initials
    {
        get
        {
            var first = FirstName?.Trim().FirstOrDefault() ?? Email.FirstOrDefault();
            var last  = LastName?.Trim().FirstOrDefault();
            return $"{first}{last}".ToUpperInvariant();
        }
    }
}

public record StaffStoreOption(int Id, string Name);

/// <summary>Response of <c>DELETE .../{userId}/permanent</c>.</summary>
public record DeleteUserResult(bool KeptForHistory);

/// <summary>Shared model of <c>UserEditorDialog</c> for creating and editing operators and cashiers.</summary>
public class UserEditorModel
{
    public StaffKind Kind { get; set; }

    /// <summary>Null when creating a new user.</summary>
    public string? Id { get; set; }
    public bool IsNew => string.IsNullOrEmpty(Id);

    public string FirstName { get; set; } = string.Empty;
    public string LastName  { get; set; } = string.Empty;
    public string Email     { get; set; } = string.Empty;

    /// <summary>Cashiers only. Fixed when editing or when the dialog was opened for a specific store.</summary>
    public int? StoreId { get; set; }
    public bool StoreLocked { get; set; }
    public IReadOnlyList<StaffStoreOption> Stores { get; set; } = [];
    public string? StoreName => Stores.FirstOrDefault(s => s.Id == StoreId)?.Name;

    public string Password        { get; set; } = string.Empty;
    public string ConfirmPassword { get; set; } = string.Empty;

    /// <summary>Edit mode: whether the "Change password" section is open.</summary>
    public bool ChangePassword { get; set; }

    public bool CanDelete { get; set; }

    /// <summary>
    /// Performs the save. Returns an error message to show inside the dialog, or null on success
    /// (the dialog then closes). Keeps the typed values when, e.g., the email is already taken.
    /// </summary>
    public Func<UserEditorModel, Task<string?>>? SubmitAsync { get; set; }

    /// <summary>Set by the dialog when the user chose Delete in the danger zone.</summary>
    public bool DeleteRequested { get; set; }

    public bool SetsPassword => IsNew || ChangePassword;
}

/// <summary>Sign-in details shown once after a user is created or their password changed.</summary>
public record CredentialsModel(string Heading, string Name, string Email, string Password, string? StoreName);

/// <summary>Client-side mirror of the API's Identity password policy (ApiService/Program.cs).</summary>
public static class StaffPassword
{
    public const int MinLength = 8;

    // No 0/O, 1/l/I: the password is read out or copied by hand to POS cashiers.
    private const string Upper  = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower  = "abcdefghijkmnpqrstuvwxyz";
    private const string Digits = "23456789";

    // ASCII ranges on purpose: ASP.NET Identity's PasswordValidator only counts A-Z / a-z / 0-9,
    // so e.g. a Greek capital must not tick the "uppercase" rule here.
    public static bool HasLength(string? p) => (p?.Length ?? 0) >= MinLength;
    public static bool HasDigit(string? p)  => p?.Any(char.IsAsciiDigit) == true;
    public static bool HasUpper(string? p)  => p?.Any(char.IsAsciiLetterUpper) == true;
    public static bool HasLower(string? p)  => p?.Any(char.IsAsciiLetterLower) == true;

    public static bool MeetsPolicy(string? p) => HasLength(p) && HasDigit(p) && HasUpper(p) && HasLower(p);

    public static string Generate(int length = 10)
    {
        var all = Upper + Lower + Digits;
        var chars = new char[length];
        chars[0] = Upper[RandomNumberGenerator.GetInt32(Upper.Length)];
        chars[1] = Lower[RandomNumberGenerator.GetInt32(Lower.Length)];
        chars[2] = Digits[RandomNumberGenerator.GetInt32(Digits.Length)];
        for (var i = 3; i < length; i++)
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }
}
