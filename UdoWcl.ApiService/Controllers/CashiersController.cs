using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

/// <summary>
/// Manages CashierPos accounts for a specific store.
/// PlatformAdmins may manage any company; Operators only their own (companyId claim).
/// </summary>
[ApiController]
[Route("api/companies/{companyId:int}/stores/{storeId:int}/cashiers")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class CashiersController(
    IAuthService authService,
    UserManager<AppUser> userManager) : ControllerBase
{
    /// <summary>List all cashiers of a company, across its stores.</summary>
    [HttpGet("/api/companies/{companyId:int}/cashiers")]
    public async Task<ActionResult<ApiResponse<IEnumerable<OperatorDto>>>> GetAllForCompany(int companyId)
    {
        if (!StaffUserHelpers.CanAccessCompany(User, companyId)) return Forbid();

        var cashiers = await userManager.Users
            .Include(u => u.Store)
            .Where(u => u.CompanyId == companyId && u.UserType == "CashierPos" && u.DeletedAt == null)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .ToListAsync();

        return Ok(ApiResponse<IEnumerable<OperatorDto>>.Ok(cashiers.Select(StaffUserHelpers.ToDto)));
    }

    /// <summary>List all cashiers for a store.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<OperatorDto>>>> GetAll(int companyId, int storeId)
    {
        if (!StaffUserHelpers.CanAccessCompany(User, companyId)) return Forbid();

        var cashiers = await userManager.Users
            .Include(u => u.Store)
            .Where(u => u.CompanyId == companyId && u.StoreId == storeId && u.UserType == "CashierPos" && u.DeletedAt == null)
            .ToListAsync();

        return Ok(ApiResponse<IEnumerable<OperatorDto>>.Ok(cashiers.Select(StaffUserHelpers.ToDto)));
    }

    /// <summary>Create a CashierPos account for a store (active immediately).</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<OperatorDto>>> Create(
        int companyId, int storeId, CreateCashierRequest request)
    {
        if (!StaffUserHelpers.CanAccessCompany(User, companyId)) return Forbid();
        if (request.CompanyId != companyId || request.StoreId != storeId)
            return BadRequest(ApiResponse<OperatorDto>.Fail("IdMismatch"));

        var (success, error, dto) = await authService.CreateCashierDirectAsync(request);
        if (!success)
            return BadRequest(ApiResponse<OperatorDto>.Fail(error ?? "CreateFailed"));

        return Ok(ApiResponse<OperatorDto>.Ok(dto!));
    }

    /// <summary>Update name / email (and optionally password) of a cashier.</summary>
    [HttpPut("{userId}")]
    public async Task<ActionResult<ApiResponse<OperatorDto>>> Update(
        int companyId, int storeId, string userId, UpdateUserRequest request)
    {
        if (!StaffUserHelpers.CanAccessCompany(User, companyId)) return Forbid();
        var user = await FindCashierAsync(companyId, storeId, userId);
        if (user is null) return NotFound(ApiResponse<OperatorDto>.Fail("UserNotFound"));

        var error = await StaffUserHelpers.ApplyUpdateAsync(userManager, user, request);
        if (error is not null) return BadRequest(ApiResponse<OperatorDto>.Fail(error));

        return Ok(ApiResponse<OperatorDto>.Ok(StaffUserHelpers.ToDto(user)));
    }

    /// <summary>Deactivate a cashier account (reversible; the account keeps its details).</summary>
    [HttpDelete("{userId}")]
    public Task<ActionResult<ApiResponse<object>>> Deactivate(int companyId, int storeId, string userId)
        => SetActiveAsync(companyId, storeId, userId, false);

    /// <summary>Reactivate a cashier account.</summary>
    [HttpPost("{userId}/reactivate")]
    public Task<ActionResult<ApiResponse<object>>> Reactivate(int companyId, int storeId, string userId)
        => SetActiveAsync(companyId, storeId, userId, true);

    /// <summary>
    /// Permanently delete a cashier. If past records reference the account it is anonymised and
    /// locked instead (see <see cref="IAuthService.DeleteStaffUserAsync"/>).
    /// </summary>
    [HttpDelete("{userId}/permanent")]
    public async Task<ActionResult<ApiResponse<DeleteUserResponse>>> Delete(int companyId, int storeId, string userId)
    {
        if (!StaffUserHelpers.CanAccessCompany(User, companyId)) return Forbid();
        if (userId == StaffUserHelpers.CurrentUserId(User))
            return BadRequest(ApiResponse<DeleteUserResponse>.Fail("CannotDeleteSelf"));

        var user = await FindCashierAsync(companyId, storeId, userId);
        if (user is null) return NotFound(ApiResponse<DeleteUserResponse>.Fail("UserNotFound"));

        return await authService.DeleteStaffUserAsync(userId) switch
        {
            StaffDeleteResult.Deleted    => Ok(ApiResponse<DeleteUserResponse>.Ok(new DeleteUserResponse(false))),
            StaffDeleteResult.Anonymised => Ok(ApiResponse<DeleteUserResponse>.Ok(new DeleteUserResponse(true))),
            StaffDeleteResult.NotFound   => NotFound(ApiResponse<DeleteUserResponse>.Fail("UserNotFound")),
            _                            => BadRequest(ApiResponse<DeleteUserResponse>.Fail("DeleteFailed"))
        };
    }

    private async Task<ActionResult<ApiResponse<object>>> SetActiveAsync(
        int companyId, int storeId, string userId, bool active)
    {
        if (!StaffUserHelpers.CanAccessCompany(User, companyId)) return Forbid();
        var user = await FindCashierAsync(companyId, storeId, userId);
        if (user is null) return NotFound(ApiResponse<object>.Fail("UserNotFound"));

        user.IsActive = active;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded) return BadRequest(ApiResponse<object>.Fail("UpdateFailed"));
        if (!active) await authService.LogoutOperatorAsync(userId);
        return Ok(ApiResponse.OkEmpty());
    }

    private Task<AppUser?> FindCashierAsync(int companyId, int storeId, string userId) =>
        userManager.Users
            .Include(u => u.Store)
            .FirstOrDefaultAsync(u => u.Id == userId
                && u.CompanyId == companyId
                && u.StoreId == storeId
                && u.UserType == "CashierPos"
                && u.DeletedAt == null);
}
