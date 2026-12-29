using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using System.Text.Json;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/[controller]")]
[Authorize(Roles = "PlatformAdmin,Operator,CashierPos,Member")]
public class ReceiptsController(IReceiptService receiptService, IIdempotencyService idempotency) : ControllerBase
{
    /// <summary>Scan a receipt QR and award points to the member.</summary>
    [HttpPost("scan")]
    public async Task<ActionResult<ApiResponse<ReceiptDto>>> Scan(int companyId, ScanReceiptRequest request)
    {
        var scannedBy = User.FindFirstValue("userType") == "Member" ? "Member" : "Operator";
        // Idempotency replay check
        var existing = await idempotency.GetAsync("ReceiptScan", request.IdempotencyKey);
        if (existing is not null)
        {
            if (!existing.BelongsTo(companyId))
                return Conflict(ApiResponse<ReceiptDto>.Fail("ConcurrentDuplicateKey"));
            var payload = JsonSerializer.Deserialize<ApiResponse<ReceiptDto>>(existing.ResponsePayload ?? string.Empty);
            return StatusCode(existing.ResponseStatusCode, payload);
        }

        var (success, error, receipt) = await receiptService.ScanAsync(companyId, request, scannedBy);
        if (!success)
            return BadRequest(ApiResponse<ReceiptDto>.Fail(error ?? "ScanFailed"));
        return Ok(ApiResponse<ReceiptDto>.Ok(receipt!));
    }

    /// <summary>Get all receipts for a member.</summary>
    [HttpGet("member/{memberId:int}")]
    public async Task<ActionResult<ApiResponse<IEnumerable<ReceiptDto>>>> GetByMember(int companyId, int memberId)
    {
        if (this.ForbidIfNotOwnMember(memberId) is { } forbidden) return forbidden;
        var result = await receiptService.GetByMemberAsync(companyId, memberId);
        return Ok(ApiResponse<IEnumerable<ReceiptDto>>.Ok(result));
    }

    /// <summary>
    /// Company-wide, filterable, paged receipt browse for operators/admins (web only).
    /// Not consumed by the mobile app.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<ReceiptBrowseResult>>> Browse(
        int companyId,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int? storeId = null,
        [FromQuery] int? memberId = null,
        [FromQuery] string? memberSearch = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] bool includeSummary = false)
    {
        // Operators are confined to their own company; PlatformAdmin may query any.
        if (!User.IsInRole("PlatformAdmin"))
        {
            var userCompanyId = User.FindFirstValue("companyId");
            if (userCompanyId == null || int.Parse(userCompanyId) != companyId)
                return Forbid();
        }

        if (page < 1) page = 1;
        if (pageSize is < 1 or > 100) pageSize = 25;

        // `from` is an inclusive and `to` an exclusive UTC instant, computed by the caller from its local days.
        DateTime? fromUtc = from?.ToUniversalTime();
        DateTime? toUtc = to?.ToUniversalTime();

        // Guard against unbounded ranges (protects the DB; still generous).
        if (fromUtc is { } fu && toUtc is { } tu && (tu - fu).TotalDays > 366)
            return BadRequest(ApiResponse<ReceiptBrowseResult>.Fail("DateRangeTooLarge"));

        var result = await receiptService.GetCompanyReceiptsAsync(
            companyId, fromUtc, toUtc, storeId, memberId, memberSearch, page, pageSize, includeSummary);
        return Ok(ApiResponse<ReceiptBrowseResult>.Ok(result));
    }
    [HttpGet("member/{memberId:int}/balance")]
    public async Task<ActionResult<ApiResponse<double>>> GetBalance(int companyId, int memberId)
    {
        if (this.ForbidIfNotOwnMember(memberId) is { } forbidden) return forbidden;
        var balance = await receiptService.GetBalanceAsync(companyId, memberId);
        return Ok(ApiResponse<double>.Ok(balance));
    }

    /// <summary>Get paged transactions for a member, with expiry dates derived from the reward scheme.</summary>
    [HttpGet("member/{memberId:int}/transactions")]
    public async Task<ActionResult<ApiResponse<PagedResult<TransactionDto>>>> GetTransactions(
        int companyId, int memberId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? kind = null, [FromQuery] string? search = null)
    {
        if (this.ForbidIfNotOwnMember(memberId) is { } forbidden) return forbidden;
        if (page < 1) page = 1;
        if (pageSize is < 1 or > 100) pageSize = 20;
        var result = await receiptService.GetTransactionsAsync(memberId, companyId, page, pageSize, kind, search);
        return Ok(ApiResponse<PagedResult<TransactionDto>>.Ok(result));
    }

    /// <summary>
    /// The member's receipts scanned before AADE had them (last 30 days) and what became of each:
    /// Waiting, Credited, GaveUp or Rejected. Read-only; older apps never call it.
    /// </summary>
    [HttpGet("member/{memberId:int}/pending")]
    public async Task<ActionResult<ApiResponse<List<PendingReceiptDto>>>> GetPendingReceipts(int companyId, int memberId)
    {
        if (this.ForbidIfNotOwnMember(memberId) is { } forbidden) return forbidden;

        // Everyone except PlatformAdmin is confined to the company in their token.
        if (!User.IsInRole("PlatformAdmin")
            && !(int.TryParse(User.FindFirstValue("companyId"), out var ownCompanyId) && ownCompanyId == companyId))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));

        var result = await receiptService.GetPendingReceiptsAsync(companyId, memberId);
        return Ok(ApiResponse<List<PendingReceiptDto>>.Ok(result));
    }

    /// <summary>Export all transactions for a member (capped at 10,000 rows), honouring the same filters as the paged list.</summary>
    [HttpGet("member/{memberId:int}/transactions/export")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<List<TransactionDto>>>> ExportTransactions(
        int companyId, int memberId,
        [FromQuery] string? kind = null, [FromQuery] string? search = null)
    {
        var result = await receiptService.ExportTransactionsAsync(memberId, companyId, kind, search);
        return Ok(ApiResponse<List<TransactionDto>>.Ok(result));
    }

    /// <summary>Manual points adjustment (operator only).</summary>
    [HttpPost("adjust")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> Adjust(int companyId, ManualAdjustmentRequest request)
    {
        var operatorId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        await receiptService.ManualAdjustmentAsync(companyId, request, operatorId);
        return Ok(ApiResponse.OkEmpty());
    }
}
