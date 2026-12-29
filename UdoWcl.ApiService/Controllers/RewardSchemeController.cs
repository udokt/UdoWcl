using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/reward-scheme")]
// CashierPos may READ the scheme (the POS registration flow pre-checks IsActive before
// sending an OTP). Writing the scheme stays restricted to PlatformAdmin,Operator on the PUT.
[Authorize(Roles = "PlatformAdmin,Operator,CashierPos")]
public class RewardSchemeController(AppDbContext db) : ControllerBase
{
    private const int MaxLineRetentionMonths = 60;

    [HttpGet]
    public async Task<ActionResult<ApiResponse<RewardSchemeDto?>>> Get(int companyId)
    {
        var s = await db.RewardSchemes.FirstOrDefaultAsync(x => x.CompanyId == companyId);
        return Ok(ApiResponse<RewardSchemeDto?>.Ok(s is null ? null : Map(s)));
    }

    [HttpPut]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<RewardSchemeDto>>> Upsert(
        int companyId, SaveRewardSchemeRequest req)
    {
        var s = await db.RewardSchemes.FirstOrDefaultAsync(x => x.CompanyId == companyId);
        if (s is null)
        {
            s = new RewardScheme { CompanyId = companyId };
            db.RewardSchemes.Add(s);
        }

        var captureMode = s.LineCaptureMode;
        if (req.LineCaptureMode is not null
            && !(Enum.TryParse(req.LineCaptureMode, out captureMode) && Enum.IsDefined(captureMode)))
            return BadRequest(ApiResponse<RewardSchemeDto>.Fail("InvalidLineCaptureMode"));

        // A missing value never clears the period: lines already stored would then be kept for ever.
        var retentionMonths = req.ReceiptLineRetentionMonths ?? s.ReceiptLineRetentionMonths;
        if (retentionMonths is < 1 or > MaxLineRetentionMonths)
            return BadRequest(ApiResponse<RewardSchemeDto>.Fail("InvalidLineRetention"));
        if (captureMode != LineCaptureMode.Off && retentionMonths is null)
            return BadRequest(ApiResponse<RewardSchemeDto>.Fail("LineRetentionRequired"));

        s.LineCaptureMode            = captureMode;
        s.ReceiptLineRetentionMonths = retentionMonths;

        s.PointsCurrencyName    = req.PointsCurrencyName;
        s.IsActive              = req.IsActive;
        s.DefaultPointsPerEuro  = req.DefaultPointsPerEuro;
        s.DefaultPointsPerLitre = req.DefaultPointsPerLitre;
        s.MinReceiptValueEuro   = req.MinReceiptValueEuro;
        s.MaxReceiptsPerDay     = req.MaxReceiptsPerDay;
        s.MaxReceiptAgeDaysBeforeRegistration = req.MaxReceiptAgeDaysBeforeRegistration;
        s.MaxReceiptAgeDays     = req.MaxReceiptAgeDays;
        s.AadeSmallReceiptMaxPerDay     = req.AadeSmallReceiptMaxPerDay;
        s.AadeSmallReceiptThresholdEuro = req.AadeSmallReceiptThresholdEuro;
        s.MinPointsToRedeem     = req.MinPointsToRedeem;
        s.RedeemStepPoints      = req.RedeemStepPoints;
        s.ExpiryPolicy          = req.ExpiryPolicy;
        s.ExpiryMonths          = req.ExpiryMonths;
        s.AutoUpgradeTier       = req.AutoUpgradeTier;
        s.AutoDowngradeTier     = req.AutoDowngradeTier;
        s.PointsRoundingMode    = req.PointsRoundingMode;
        s.AadeRetryMaxCount     = req.AadeRetryMaxCount;
        s.EuroPerPoint          = req.EuroPerPoint;

        await db.SaveChangesAsync();
        return Ok(ApiResponse<RewardSchemeDto>.Ok(Map(s)));
    }

    private static RewardSchemeDto Map(RewardScheme s) =>
        new(s.Id, s.CompanyId, s.PointsCurrencyName, s.IsActive,
            s.DefaultPointsPerEuro, s.DefaultPointsPerLitre, s.MinReceiptValueEuro,
            s.MaxReceiptsPerDay,
            s.MinPointsToRedeem, s.RedeemStepPoints, s.ExpiryPolicy, s.ExpiryMonths,
            s.AutoUpgradeTier, s.AutoDowngradeTier, s.PointsRoundingMode, s.AadeRetryMaxCount, s.EuroPerPoint,
            s.MaxReceiptAgeDaysBeforeRegistration, s.MaxReceiptAgeDays,
            s.AadeSmallReceiptMaxPerDay, s.AadeSmallReceiptThresholdEuro,
            s.LineCaptureMode.ToString(), s.ReceiptLineRetentionMonths);
}
