using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.ApiService.Services.Qivos;

namespace UdoWcl.ApiService.Controllers;

[Route("api/migration")]
[ApiController]
[Authorize(Roles = "PlatformAdmin")]
public class MigrationController(
    QivosMigrationService migrationService, PointsExpiryBackfillService expiryBackfill) : ControllerBase
{
    /// <summary>
    /// Migrates all Qivos members to UdoWcl members table. Idempotent: re-runs skip duplicates.
    /// Pass ?dryRun=true to validate without inserting and inspect the error summary.
    /// </summary>
    [HttpPost("qivos-members")]
    public async Task<ActionResult<QivosMigrationResultDto>> MigrateQivosMembers(
        [FromQuery] bool dryRun = false)
    {
        var result = await migrationService.RunAsync(dryRun);
        return Ok(result);
    }

    /// <summary>
    /// Migrates pending QivosPointLog rows into PointsExpiries.
    /// </summary>
    [HttpPost("qivos-point-expiries")]
    public async Task<ActionResult<QivosMigrationResultDto>> MigrateQivosPointExpiries(
        [FromQuery] bool dryRun = false)
    {
        var result = await migrationService.RunPointsExpiryAsync(dryRun);
        return Ok(result);
    }

    /// <summary>
    /// Rebuilds PointsExpiry.RemainingPoints by replaying each member's ledger (FIFO spends).
    /// Processes every member that still has a NULL lot, or only <paramref name="memberId"/>
    /// (forced). Idempotent. Pass ?dryRun=true first and review the report.
    /// </summary>
    [HttpPost("points-expiry-backfill")]
    public async Task<ActionResult<PointsExpiryBackfillResultDto>> BackfillPointsExpiry(
        [FromQuery] bool dryRun = false, [FromQuery] int? memberId = null, CancellationToken ct = default)
    {
        var result = await expiryBackfill.RunAsync(dryRun, memberId, ct);
        return Ok(result);
    }
}
