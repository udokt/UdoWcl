using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

/// <summary>Shared logic for the operator and cashier management controllers (company scoping is also used by the member list).</summary>
internal static class StaffUserHelpers
{
    public static bool CanAccessCompany(ClaimsPrincipal user, int companyId)
    {
        if (user.IsInRole("PlatformAdmin"))
            return true;

        var claim = user.FindFirstValue("companyId");
        return int.TryParse(claim, out var userCompanyId) && userCompanyId == companyId;
    }

    public static string? CurrentUserId(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");

    /// <summary>
    /// Applies a profile (and optional password) update. The new password is validated before anything
    /// is saved so a rejected password never leaves a half-applied edit. Returns an error code / message
    /// or null on success.
    /// </summary>
    public static async Task<string?> ApplyUpdateAsync(
        UserManager<AppUser> userManager, AppUser user, UpdateUserRequest request)
    {
        var newPassword = string.IsNullOrWhiteSpace(request.NewPassword) ? null : request.NewPassword;
        if (newPassword is not null)
        {
            foreach (var validator in userManager.PasswordValidators)
            {
                var check = await validator.ValidateAsync(userManager, user, newPassword);
                if (!check.Succeeded) return Describe(check);
            }
        }

        user.FirstName = request.FirstName;
        user.LastName  = request.LastName;
        user.Email     = request.Email;
        user.UserName  = request.Email;

        var updated = await userManager.UpdateAsync(user);
        if (!updated.Succeeded) return Describe(updated);

        if (newPassword is not null)
        {
            var token  = await userManager.GeneratePasswordResetTokenAsync(user);
            var result = await userManager.ResetPasswordAsync(user, token, newPassword);
            if (!result.Succeeded) return Describe(result);
        }

        return null;
    }

    public static OperatorDto ToDto(AppUser u) => new(
        u.Id,
        u.Email ?? string.Empty,
        u.FirstName,
        u.LastName,
        u.UserType,
        u.CompanyId,
        u.StoreId,
        u.Store?.BusinessName,
        u.IsActive);

    private static string Describe(IdentityResult result) =>
        result.Errors.Any(e => e.Code is "DuplicateUserName" or "DuplicateEmail")
            ? "EmailAlreadyExists"
            : string.Join("; ", result.Errors.Select(e => e.Description));
}
