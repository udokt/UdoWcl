using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/version")]
[AllowAnonymous]
public class VersionController(IConfiguration config) : ControllerBase
{
    /// <summary>
    /// Check whether the calling app version is supported, needs a soft update, or is current.
    /// </summary>
    /// <param name="version">App version string, e.g. "2.0.1"</param>
    /// <param name="platform">Platform identifier: "ios" or "android"</param>
    [HttpGet("check")]
    public ActionResult<ApiResponse<VersionCheckResponse>> Check(
        [FromQuery] string version,
        [FromQuery] string platform)
    {
        var section = config.GetSection("AppVersion");
        var minimumRaw = section["MinimumVersion"] ?? "1.0.0";
        var latestRaw  = section["LatestVersion"]  ?? "1.0.0";

        var storeUrl = platform.Equals("android", StringComparison.OrdinalIgnoreCase)
            ? section["AndroidStoreUrl"] ?? string.Empty
            : section["IosStoreUrl"]     ?? string.Empty;

        if (!Version.TryParse(version,    out var current) ||
            !Version.TryParse(minimumRaw, out var minimum) ||
            !Version.TryParse(latestRaw,  out var latest))
        {
            return BadRequest(ApiResponse<VersionCheckResponse>.Fail("Invalid version format."));
        }

        var response = new VersionCheckResponse(
            IsSupported:     current >= minimum,
            IsCurrent:       current >= latest,
            MinimumVersion:  minimumRaw,
            LatestVersion:   latestRaw,
            StoreUrl:        storeUrl);

        return Ok(ApiResponse<VersionCheckResponse>.Ok(response));
    }
}

public record VersionCheckResponse(
    bool   IsSupported,
    bool   IsCurrent,
    string MinimumVersion,
    string LatestVersion,
    string StoreUrl);
