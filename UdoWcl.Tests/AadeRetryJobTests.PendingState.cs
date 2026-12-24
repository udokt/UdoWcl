using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;
using Xunit;

namespace UdoWcl.Tests;

/// <summary>
/// Opt-in "waiting for AADE" state: the ReceiptPendingAade scan code and the member's
/// pending-receipts list. Older apps never opt in and must see no change.
/// </summary>
public partial class AadeRetryJobTests
{
    [Theory]
    [InlineData(true,  false, "Pending", 0, "ReceiptPendingAade")]   // same member, still retried
    [InlineData(false, false, "Pending", 0, "ReceiptAlreadyQueued")] // older app, unchanged
    [InlineData(true,  true,  "Pending", 0, "ReceiptAlreadyQueued")] // queued by another member
    [InlineData(true,  false, "Pending", 5, "ReceiptAlreadyQueued")] // retry limit reached
    [InlineData(true,  false, "Failed",  0, "ReceiptAlreadyQueued")] // closed by the job
    public async Task Rescan_OfQueuedReceipt_PendingCodeOnlyForOwnerWhileStillRetried(
        bool supportsPendingState, bool queuedByOtherMember, string status, int retryCount, string expectedError)
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow);
        var row = await db.PendingReceipts.SingleAsync();
        row.Status = status;
        row.RetryCount = retryCount;
        if (queuedByOtherMember)
            row.MemberId = (await AddMemberAsync(db, company.Id, "6922222222")).Id;
        await db.SaveChangesAsync();

        var result = await CreateReceiptService(db, new StubHttpClientFactory(AadeWarningHtml())).ScanAsync(company.Id,
            new ScanReceiptRequest(QrUrl, member.MobileNumber, ScanSource.AndroidApp, "k1", supportsPendingState), "Member");

        Assert.False(result.success);
        Assert.Equal(expectedError, result.error);
        Assert.Equal("ReceiptAlreadyQueued", (await db.ReceiptScanAttempts.SingleAsync()).ReasonCode);
        Assert.Single(db.PendingReceipts);
    }

    /// <summary>Epsilon's ReceiptNotSent is a real rejection (nothing is queued), so the flag must not change it.</summary>
    [Fact]
    public async Task EpsilonReceiptNotSent_IsNotTurnedIntoPending_EvenWhenClientOptsIn()
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow, queuePending: false);
        const string xml =
            "<Invoice xmlns:cbc='urn:cbc'><cbc:CompanyID>EL123456789</cbc:CompanyID>" +
            "<cbc:IssueDate>2026-11-20</cbc:IssueDate><cbc:PayableAmount>40.00</cbc:PayableAmount></Invoice>";

        var result = await CreateReceiptService(db, new StubHttpClientFactory(xml)).ScanAsync(company.Id,
            new ScanReceiptRequest("https://epsilondigital12.epsilonnet.gr/fd/abc", member.MobileNumber,
                ScanSource.AndroidApp, "k1", SupportsPendingState: true), "Member");

        Assert.Equal("ReceiptNotSent", result.error);
        Assert.Empty(db.PendingReceipts);
    }

    [Fact]
    public async Task GetPendingReceipts_WorksOutStatusOnServer_AndHidesInternalDetails()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow, queuePending: false);
        var other = await AddMemberAsync(db, company.Id, "6922222222");
        var now = DateTime.UtcNow;

        var waiting   = Queue(db, member.Id, "w",  "Pending",   now.AddHours(-2));
        var gaveUp    = Queue(db, member.Id, "g",  "Pending",   now.AddDays(-6), retryCount: 5);
        var credited  = Queue(db, member.Id, "c",  "Completed", now.AddDays(-2), processedAt: now.AddDays(-1));
        var tooOld    = Queue(db, member.Id, "r",  "Failed",    now.AddDays(-3), processedAt: now.AddDays(-3), lastError: "ReceiptTooOld");
        var internalF = Queue(db, member.Id, "i",  "Failed",    now.AddDays(-3), processedAt: now.AddDays(-3),
            lastError: $"TaxMachine {Serial} not registered to company {company.Id}");
        var someoneElses = Queue(db, member.Id, "o", "Completed", now.AddDays(-2), processedAt: now.AddDays(-1));
        Queue(db, member.Id, "old-done", "Completed", now.AddDays(-10), processedAt: now.AddDays(-8));
        Queue(db, member.Id, "too-old",  "Pending",   now.AddDays(-31));
        Queue(db, other.Id,  "theirs",   "Pending",   now.AddHours(-1));

        db.Receipts.AddRange(
            new Receipt { Id = "rc", MemberId = member.Id, StoreId = store.Id, TaxMachineSerial = Serial, Provider = "aade",
                          QrUrl = Url("c"), PointsAwarded = 23, ReceiptDateTime = now.AddDays(-2) },
            new Receipt { Id = "ro", MemberId = other.Id, StoreId = store.Id, TaxMachineSerial = Serial, Provider = "aade",
                          QrUrl = Url("o"), PointsAwarded = 10, ReceiptDateTime = now.AddDays(-2) });
        await db.SaveChangesAsync();

        var result = await CreateReceiptService(db, new StubHttpClientFactory("")).GetPendingReceiptsAsync(company.Id, member.Id);

        Assert.Equal(
            new[] { waiting.Id, credited.Id, someoneElses.Id, tooOld.Id, internalF.Id, gaveUp.Id }.OrderBy(i => i),
            result.Select(r => r.Id).OrderBy(i => i));
        Assert.Equal(result.OrderByDescending(r => r.ScannedAt).Select(r => r.Id), result.Select(r => r.Id));

        var byId = result.ToDictionary(r => r.Id);
        Assert.Equal(PendingReceiptStatus.Waiting, byId[waiting.Id].Status);
        Assert.Null(byId[waiting.Id].ProcessedAt);
        Assert.Equal("S", byId[waiting.Id].StoreName);

        Assert.Equal(PendingReceiptStatus.GaveUp, byId[gaveUp.Id].Status);
        Assert.Null(byId[gaveUp.Id].PointsAwarded);

        Assert.Equal(PendingReceiptStatus.Credited, byId[credited.Id].Status);
        Assert.Equal(23, byId[credited.Id].PointsAwarded);
        Assert.NotNull(byId[credited.Id].ProcessedAt);

        Assert.Equal(PendingReceiptStatus.Rejected, byId[someoneElses.Id].Status);
        Assert.Equal("ReceiptAlreadyExists", byId[someoneElses.Id].ReasonCode);
        Assert.Null(byId[someoneElses.Id].PointsAwarded);

        Assert.Equal(PendingReceiptStatus.Rejected, byId[tooOld.Id].Status);
        Assert.Equal("ReceiptTooOld", byId[tooOld.Id].ReasonCode);

        Assert.Equal(PendingReceiptStatus.Rejected, byId[internalF.Id].Status);
        Assert.Null(byId[internalF.Id].ReasonCode);

        Assert.Null(typeof(PendingReceiptDto).GetProperty("QrUrl"));
        Assert.Null(typeof(PendingReceiptDto).GetProperty("LastError"));
        Assert.Null(typeof(PendingReceiptDto).GetProperty("RetryCount"));
    }

    [Fact]
    public async Task GetPendingReceipts_RetryLimitComesFromTheCompanyScheme()
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, s => s.AadeRetryMaxCount = 2, DateTime.UtcNow.AddDays(-2));
        (await db.PendingReceipts.SingleAsync()).RetryCount = 2;
        await db.SaveChangesAsync();

        var result = await CreateReceiptService(db, new StubHttpClientFactory("")).GetPendingReceiptsAsync(company.Id, member.Id);

        Assert.Equal(PendingReceiptStatus.GaveUp, Assert.Single(result).Status);
    }

    [Fact]
    public async Task GetPendingReceipts_IgnoresRowsOnAnotherCompanysTaxMachine()
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow);

        var result = await CreateReceiptService(db, new StubHttpClientFactory("")).GetPendingReceiptsAsync(company.Id + 1, member.Id);

        Assert.Empty(result);
    }

    [Fact]
    public async Task PendingEndpoint_ReturnsOwnRows_ForMember()
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow);

        var result = await CreateController(db, Principal("Member", company.Id, member.Id))
            .GetPendingReceipts(company.Id, member.Id);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<ApiResponse<List<PendingReceiptDto>>>(ok.Value);
        Assert.Equal(PendingReceiptStatus.Waiting, Assert.Single(body.Data!).Status);
    }

    [Fact]
    public async Task PendingEndpoint_Forbids_MemberReadingAnotherMember()
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow);

        var result = await CreateController(db, Principal("Member", company.Id, member.Id + 1))
            .GetPendingReceipts(company.Id, member.Id);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Theory]
    [InlineData("Member")]
    [InlineData("Operator")]
    public async Task PendingEndpoint_Forbids_TokenForAnotherCompany(string role)
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow);

        var result = await CreateController(db, Principal(role, company.Id + 1, member.Id))
            .GetPendingReceipts(company.Id, member.Id);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    private static string Url(string suffix) => $"https://mydata.aade.gr/receipt/{suffix}";

    private static PendingReceipt Queue(AppDbContext db, int memberId, string suffix, string status, DateTime createdAt,
        int retryCount = 0, DateTime? processedAt = null, string? lastError = null)
    {
        var row = new PendingReceipt
        {
            QrUrl = Url(suffix), TaxMachineSerial = Serial, MemberId = memberId, Status = status,
            RetryCount = retryCount, CreatedAt = createdAt, ProcessedAt = processedAt, LastError = lastError
        };
        db.PendingReceipts.Add(row);
        db.SaveChanges();
        return row;
    }

    private static async Task<Member> AddMemberAsync(AppDbContext db, int companyId, string mobile)
    {
        var member = new Member { CompanyId = companyId, MobileNumber = mobile, ProfileCompleted = true, RegDate = DateTime.UtcNow.AddYears(-1) };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static ReceiptsController CreateController(AppDbContext db, ClaimsPrincipal user) =>
        new(CreateReceiptService(db, new StubHttpClientFactory("")), new IdempotencyService(db))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };

    private static ClaimsPrincipal Principal(string role, int companyId, int memberId) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, role),
            new Claim("companyId", companyId.ToString()),
            new Claim("memberId", memberId.ToString())
        ], "TestAuth"));
}
