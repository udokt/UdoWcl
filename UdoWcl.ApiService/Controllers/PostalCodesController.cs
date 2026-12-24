using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/postal-codes")]
public class PostalCodesController(
    AppDbContext db,
    ElPostcodesDbContext postcodes,
    ILogger<PostalCodesController> logger) : ControllerBase
{
    /// <summary>
    /// Returns city, municipality, regional unit and region for a Greek 5-digit postal code.
    /// Public endpoint — no authentication required.
    /// A hit in greek_postal_codes is returned as stored. A miss with a place in elpostcodes
    /// returns that place as City and a single space in the other fields. Anything else,
    /// including a failed elpostcodes query, returns 200 with the code echoed as City and
    /// empty location fields so published clients are not hard-blocked by a 404.
    /// </summary>
    [HttpGet("{code}")]
    public async Task<ActionResult<ApiResponse<PostalCodeDto>>> GetByCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length != 5 || !code.All(char.IsDigit))
            return BadRequest(ApiResponse<PostalCodeDto>.Fail("InvalidPostalCode"));

        var entry = await db.GreekPostalCodes
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Code == code);

        if (entry is not null)
            return Ok(ApiResponse<PostalCodeDto>.Ok(
                new PostalCodeDto(entry.City, entry.Municipality, entry.RegionalUnit, entry.Region)));

        var place = await TryGetElPlaceAsync(code);
        if (!string.IsNullOrWhiteSpace(place))
            return Ok(ApiResponse<PostalCodeDto>.Ok(
                new PostalCodeDto(place.Trim(), " ", " ", " ")));

        return Ok(ApiResponse<PostalCodeDto>.Ok(
            new PostalCodeDto(code, string.Empty, string.Empty, string.Empty)));
    }

    private async Task<string?> TryGetElPlaceAsync(string code)
    {
        try
        {
            return await postcodes.Postcodes
                .AsNoTracking()
                .Where(p => p.Code == code)
                .Select(p => p.Place)
                .FirstOrDefaultAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "elpostcodes lookup failed for {PostalCode}; using echo fallback", code);
            return null;
        }
    }
}
