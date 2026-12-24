using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace UdoWcl.ApiService.Common;

/// <summary>
/// Enforces object-level authorization (BOLA/IDOR protection) for member-scoped endpoints.
/// A caller authenticated purely as "Member" must only be able to act on their own member
/// record, identified by the "memberId" claim embedded in their JWT at login time.
/// Operators, CashierPos, and PlatformAdmin callers are unaffected by these checks.
/// </summary>
public static class MemberOwnershipExtensions
{
    /// <summary>True when the caller holds only the Member role (no elevated staff role).</summary>
    public static bool IsMemberOnly(this ControllerBase controller) =>
        controller.User.IsInRole("Member")
        && !controller.User.IsInRole("Operator")
        && !controller.User.IsInRole("PlatformAdmin")
        && !controller.User.IsInRole("CashierPos");

    /// <summary>The memberId claim from the caller's JWT, or null if absent/invalid.</summary>
    public static int? GetJwtMemberId(this ControllerBase controller)
    {
        var claim = controller.User.FindFirstValue("memberId");
        return int.TryParse(claim, out var id) ? id : null;
    }

    /// <summary>
    /// Returns a 403 result when the caller is Member-only and does not own <paramref name="targetMemberId"/>.
    /// Returns null when the caller is allowed to proceed (elevated role, or accessing their own data).
    /// </summary>
    public static ActionResult? ForbidIfNotOwnMember(this ControllerBase controller, int targetMemberId)
    {
        if (!controller.IsMemberOnly())
            return null;

        var ownId = controller.GetJwtMemberId();
        if (ownId is null || ownId.Value != targetMemberId)
            return controller.StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));

        return null;
    }
}
