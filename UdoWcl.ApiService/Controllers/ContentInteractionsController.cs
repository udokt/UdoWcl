using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

/// <summary>
/// Records Promotion/SpecialOffer funnel events (Impression/Click/Dismiss) from member-facing
/// clients. Conversion is never recorded here — it is read back from the existing authoritative
/// records (Redemptions, SpecialOfferCoupons) when reporting on these events.
/// </summary>
[ApiController]
[Route("api/companies/{companyId:int}/content-interactions")]
public class ContentInteractionsController(IContentInteractionService interactionService) : ControllerBase
{
    /// <summary>
    /// Records a batch of interaction events for the calling member. Batched so the mobile app
    /// can flush several impressions/clicks/dismisses (e.g. from a scrolled carousel) in one call
    /// instead of one request per card event.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = "AnyAuthPolicy")]
    public async Task<ActionResult<ApiResponse<object>>> RecordBatch(
        int companyId, [FromBody] RecordInteractionBatchRequest request, CancellationToken ct = default)
    {
        // Member-scoped only: the member id always comes from the JWT, never the request body,
        // so a client cannot record interactions against another member's funnel.
        var memberId = this.GetJwtMemberId();
        if (memberId is null)
            return Forbid();

        if (!CanAccessCompany(companyId))
            return Forbid();

        var recorded = await interactionService.RecordBatchAsync(companyId, memberId.Value,
            request.Interactions, ct);

        return Ok(ApiResponse<object>.Ok(new { recorded }));
    }

    private bool CanAccessCompany(int companyId)
    {
        if (User.IsInRole("PlatformAdmin"))
            return true;

        var claim = User.FindFirstValue("companyId");
        if (claim is null)
            return User.IsInRole("Member");

        return int.TryParse(claim, out var userCompanyId) && userCompanyId == companyId;
    }
}
