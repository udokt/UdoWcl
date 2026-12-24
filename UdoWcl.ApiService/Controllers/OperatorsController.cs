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
/// Manages operator accounts within a company.
/// All endpoints require the PlatformAdmin role; every user lookup is scoped to the route company.
/// </summary>
[ApiController]
[Route("api/companies/{companyId:int}/operators")]
[Authorize(Policy = "PlatformAdminPolicy")]
public class OperatorsController(
    IAuthService authService,
    UserManager<AppUser> userManager) : ControllerBase
{
    /// <summary>List all operators for a company.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<OperatorDto>>>> GetAll(int companyId)
    {
        var operators = await userManager.Users
            .Include(u => u.Store)
            .Where(u => u.CompanyId == companyId && u.UserType == "Operator" && u.DeletedAt == null)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .ToListAsync();

        return Ok(ApiResponse<IEnumerable<OperatorDto>>.Ok(operators.Select(StaffUserHelpers.ToDto)));
    }

    /// <summary>Get a single operator.</summary>
    [HttpGet("{userId}")]
    public async Task<ActionResult<ApiResponse<OperatorDto>>> GetById(int companyId, string userId)
    {
        var user = await FindOperatorAsync(companyId, userId);
        if (user is null) return NotFound(ApiResponse<OperatorDto>.Fail("UserNotFound"));
        return Ok(ApiResponse<OperatorDto>.Ok(StaffUserHelpers.ToDto(user)));
    }

    /// <summary>Create an operator account directly (active immediately).</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<OperatorDto>>> Create(
        int companyId, CreateOperatorRequest request)
    {
        if (request.CompanyId != companyId)
            return BadRequest(ApiResponse<OperatorDto>.Fail("CompanyIdMismatch"));

        var (success, error, dto) = await authService.CreateOperatorDirectAsync(request);
        if (!success)
            return BadRequest(ApiResponse<OperatorDto>.Fail(error ?? "CreateFailed"));

        return Ok(ApiResponse<OperatorDto>.Ok(dto!));
    }

    /// <summary>
    /// Invite a new operator. Creates an inactive account and returns the set-password token.
    /// In production, email this token to the operator.
    /// </summary>
    [HttpPost("invite")]
    public async Task<ActionResult<ApiResponse<string>>> Invite(
        int companyId, InviteOperatorRequest request)
    {
        // Ensure the request targets the correct company
        if (request.CompanyId != companyId)
            return BadRequest(ApiResponse<string>.Fail("CompanyIdMismatch"));

        var (success, error, token) = await authService.InviteOperatorAsync(request);
        if (!success)
            return BadRequest(ApiResponse<string>.Fail(error ?? "InviteFailed"));

        // TODO: email (request.Email, token) so the operator can set their password
        // For now return the token directly (development convenience)
        return Ok(ApiResponse<string>.Ok(token!));
    }

    /// <summary>Update name / email (and optionally password) of an operator.</summary>
    [HttpPut("{userId}")]
    public async Task<ActionResult<ApiResponse<OperatorDto>>> Update(int companyId, string userId, UpdateUserRequest request)
    {
        var user = await FindOperatorAsync(companyId, userId);
        if (user is null) return NotFound(ApiResponse<OperatorDto>.Fail("UserNotFound"));

        var error = await StaffUserHelpers.ApplyUpdateAsync(userManager, user, request);
        if (error is not null) return BadRequest(ApiResponse<OperatorDto>.Fail(error));

        return Ok(ApiResponse<OperatorDto>.Ok(StaffUserHelpers.ToDto(user)));
    }

    /// <summary>Deactivate an operator account (reversible; the account keeps its details).</summary>
    [HttpDelete("{userId}")]
    public Task<ActionResult<ApiResponse<object>>> Deactivate(int companyId, string userId)
        => SetActiveAsync(companyId, userId, false);

    /// <summary>Reactivate a previously deactivated operator.</summary>
    [HttpPost("{userId}/reactivate")]
    public Task<ActionResult<ApiResponse<object>>> Reactivate(int companyId, string userId)
        => SetActiveAsync(companyId, userId, true);

    /// <summary>
    /// Permanently delete an operator. If past records reference the account it is anonymised and
    /// locked instead (see <see cref="IAuthService.DeleteStaffUserAsync"/>).
    /// </summary>
    [HttpDelete("{userId}/permanent")]
    public async Task<ActionResult<ApiResponse<DeleteUserResponse>>> Delete(int companyId, string userId)
    {
        if (userId == StaffUserHelpers.CurrentUserId(User))
            return BadRequest(ApiResponse<DeleteUserResponse>.Fail("CannotDeleteSelf"));

        var user = await FindOperatorAsync(companyId, userId);
        if (user is null) return NotFound(ApiResponse<DeleteUserResponse>.Fail("UserNotFound"));

        return await authService.DeleteStaffUserAsync(userId) switch
        {
            StaffDeleteResult.Deleted    => Ok(ApiResponse<DeleteUserResponse>.Ok(new DeleteUserResponse(false))),
            StaffDeleteResult.Anonymised => Ok(ApiResponse<DeleteUserResponse>.Ok(new DeleteUserResponse(true))),
            StaffDeleteResult.NotFound   => NotFound(ApiResponse<DeleteUserResponse>.Fail("UserNotFound")),
            _                            => BadRequest(ApiResponse<DeleteUserResponse>.Fail("DeleteFailed"))
        };
    }

    private async Task<ActionResult<ApiResponse<object>>> SetActiveAsync(int companyId, string userId, bool active)
    {
        var user = await FindOperatorAsync(companyId, userId);
        if (user is null) return NotFound(ApiResponse<object>.Fail("UserNotFound"));

        user.IsActive = active;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded) return BadRequest(ApiResponse<object>.Fail("UpdateFailed"));
        if (!active) await authService.LogoutOperatorAsync(userId);
        return Ok(ApiResponse.OkEmpty());
    }

    private Task<AppUser?> FindOperatorAsync(int companyId, string userId) =>
        userManager.Users
            .Include(u => u.Store)
            .FirstOrDefaultAsync(u => u.Id == userId
                && u.CompanyId == companyId
                && u.UserType == "Operator"
                && u.DeletedAt == null);
}
