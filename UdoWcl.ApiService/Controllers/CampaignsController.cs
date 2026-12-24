using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/campaigns")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class CampaignsController(ICampaignService campaignService) : ControllerBase
{
    /// <summary>
    /// Preview the audience count for a campaign based on filters.
    /// </summary>
    [HttpPost("preview")]
    public async Task<ActionResult<ApiResponse<CampaignPreviewResponse>>> Preview(
        int companyId,
        [FromBody] CampaignPreviewRequest request)
    {
        try
        {
            // Validate company access
            if (!User.IsInRole("PlatformAdmin"))
            {
                var userCompanyId = User.FindFirstValue("companyId");
                if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                    return Forbid();
            }

            var result = await campaignService.PreviewAudienceAsync(companyId, request);

            return Ok(ApiResponse<CampaignPreviewResponse>.Ok(result));
        }
        catch (Exception ex)
        {
            return BadRequest(ApiResponse<CampaignPreviewResponse>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Create and send a campaign.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<CampaignDto>>> CreateAndSend(
        int companyId,
        [FromBody] CreateCampaignRequest request)
    {
        try
        {
            // Validate company access
            if (!User.IsInRole("PlatformAdmin"))
            {
                var userCompanyId = User.FindFirstValue("companyId");
                if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                    return Forbid();
            }

            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

            var campaign = await campaignService.CreateAndSendAsync(companyId, request, userId);

            return Ok(ApiResponse<CampaignDto>.Ok(campaign));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<CampaignDto>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<CampaignDto>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            return StatusCode(500, ApiResponse<CampaignDto>.Fail($"Failed to send campaign: {ex.Message}"));
        }
    }

    /// <summary>
    /// Update a Draft or Scheduled campaign.
    /// </summary>
    [HttpPut("{campaignId:int}")]
    public async Task<ActionResult<ApiResponse<CampaignDto>>> Update(
        int companyId,
        int campaignId,
        [FromBody] UpdateCampaignRequest request)
    {
        var forbidden = ForbidIfUnauthorized(companyId);
        if (forbidden is not null)
            return forbidden;

        try
        {
            var campaign = await campaignService.UpdateAsync(companyId, campaignId, request);
            return Ok(ApiResponse<CampaignDto>.Ok(campaign));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<CampaignDto>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<CampaignDto>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Send a Draft or Scheduled campaign now.
    /// </summary>
    [HttpPost("{campaignId:int}/send")]
    public async Task<ActionResult<ApiResponse<CampaignDto>>> SendExisting(int companyId, int campaignId)
    {
        var forbidden = ForbidIfUnauthorized(companyId);
        if (forbidden is not null)
            return forbidden;

        try
        {
            var campaign = await campaignService.SendExistingAsync(companyId, campaignId);
            return Ok(ApiResponse<CampaignDto>.Ok(campaign));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<CampaignDto>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            return StatusCode(500, ApiResponse<CampaignDto>.Fail($"Failed to send campaign: {ex.Message}"));
        }
    }

    /// <summary>
    /// Cancel a Draft, Scheduled, Queued, or Sending campaign.
    /// </summary>
    [HttpPost("{campaignId:int}/cancel")]
    public async Task<ActionResult<ApiResponse<CampaignDto>>> Cancel(int companyId, int campaignId)
    {
        var forbidden = ForbidIfUnauthorized(companyId);
        if (forbidden is not null)
            return forbidden;

        try
        {
            var campaign = await campaignService.CancelAsync(companyId, campaignId);
            return Ok(ApiResponse<CampaignDto>.Ok(campaign));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<CampaignDto>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Get a single campaign including saved audience filters.
    /// </summary>
    [HttpGet("{campaignId:int}")]
    public async Task<ActionResult<ApiResponse<CampaignDto>>> GetById(int companyId, int campaignId)
    {
        var forbidden = ForbidIfUnauthorized(companyId);
        if (forbidden is not null)
            return forbidden;

        var campaign = await campaignService.GetCampaignAsync(companyId, campaignId);
        if (campaign is null)
            return NotFound(ApiResponse<CampaignDto>.Fail("Campaign not found"));

        return Ok(ApiResponse<CampaignDto>.Ok(campaign));
    }

    /// <summary>
    /// Get live send progress for a campaign (durable counters from the background job),
    /// polled by the UI while a bulk SMS/email dispatch runs.
    /// </summary>
    [HttpGet("{campaignId:int}/progress")]
    public async Task<ActionResult<ApiResponse<CampaignProgressDto>>> GetProgress(int companyId, int campaignId)
    {
        var forbidden = ForbidIfUnauthorized(companyId);
        if (forbidden is not null)
            return forbidden;

        var progress = await campaignService.GetCampaignProgressAsync(companyId, campaignId);
        if (progress is null)
            return NotFound(ApiResponse<CampaignProgressDto>.Fail("Campaign not found"));

        return Ok(ApiResponse<CampaignProgressDto>.Ok(progress));
    }

    /// <summary>
    /// Per-store count of active members who ever scanned a receipt there (store picker hint).
    /// </summary>
    [HttpGet("store-audience")]
    public async Task<ActionResult<ApiResponse<IEnumerable<CampaignStoreAudienceDto>>>> GetStoreAudience(int companyId)
    {
        var forbidden = ForbidIfUnauthorized(companyId);
        if (forbidden is not null)
            return forbidden;

        var counts = await campaignService.GetStoreAudienceAsync(companyId);
        return Ok(ApiResponse<IEnumerable<CampaignStoreAudienceDto>>.Ok(counts));
    }

    /// <summary>
    /// Get all campaigns for a company.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<CampaignDto>>>> GetAll(int companyId)
    {
        try
        {
            // Validate company access
            if (!User.IsInRole("PlatformAdmin"))
            {
                var userCompanyId = User.FindFirstValue("companyId");
                if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                    return Forbid();
            }

            var campaigns = await campaignService.GetCampaignsAsync(companyId);

            return Ok(ApiResponse<IEnumerable<CampaignDto>>.Ok(campaigns));
        }
        catch (Exception ex)
        {
            return BadRequest(ApiResponse<IEnumerable<CampaignDto>>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Get all recipients of a specific campaign.
    /// </summary>
    [HttpGet("{campaignId:int}/recipients")]
    public async Task<ActionResult<ApiResponse<IEnumerable<CampaignRecipientDto>>>> GetCampaignRecipients(
        int companyId,
        int campaignId)
    {
        try
        {
            // Validate company access
            if (!User.IsInRole("PlatformAdmin"))
            {
                var userCompanyId = User.FindFirstValue("companyId");
                if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                    return Forbid();
            }

            var recipients = await campaignService.GetCampaignRecipientsAsync(companyId, campaignId);

            return Ok(ApiResponse<IEnumerable<CampaignRecipientDto>>.Ok(recipients));
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(ApiResponse<IEnumerable<CampaignRecipientDto>>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            return BadRequest(ApiResponse<IEnumerable<CampaignRecipientDto>>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Get measured lift/outcome results for all campaigns of a company.
    /// </summary>
    [HttpGet("results")]
    public async Task<ActionResult<ApiResponse<IEnumerable<CampaignResultDto>>>> GetResults(int companyId)
    {
        try
        {
            if (!User.IsInRole("PlatformAdmin"))
            {
                var userCompanyId = User.FindFirstValue("companyId");
                if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                    return Forbid();
            }

            var results = await campaignService.GetCampaignResultsAsync(companyId);

            return Ok(ApiResponse<IEnumerable<CampaignResultDto>>.Ok(results));
        }
        catch (Exception ex)
        {
            return BadRequest(ApiResponse<IEnumerable<CampaignResultDto>>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Get the measured lift/outcome result for a single campaign.
    /// </summary>
    [HttpGet("{campaignId:int}/result")]
    public async Task<ActionResult<ApiResponse<CampaignResultDto>>> GetResult(int companyId, int campaignId)
    {
        try
        {
            if (!User.IsInRole("PlatformAdmin"))
            {
                var userCompanyId = User.FindFirstValue("companyId");
                if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                    return Forbid();
            }

            var result = await campaignService.GetCampaignResultAsync(companyId, campaignId);
            if (result is null)
                return NotFound(ApiResponse<CampaignResultDto>.Fail("No result computed yet for this campaign."));

            return Ok(ApiResponse<CampaignResultDto>.Ok(result));
        }
        catch (Exception ex)
        {
            return BadRequest(ApiResponse<CampaignResultDto>.Fail(ex.Message));
        }
    }

    private ActionResult? ForbidIfUnauthorized(int companyId)
    {
        if (!User.IsInRole("PlatformAdmin"))
        {
            var userCompanyId = User.FindFirstValue("companyId");
            if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                return Forbid();
        }

        return null;
    }
}
