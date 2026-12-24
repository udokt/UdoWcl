using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

/// <summary>
/// A member may only confirm an OTP redemption challenge issued for themselves; otherwise they
/// could guess another member's OTP and receive that member's coupon.
/// </summary>
public class RedemptionConfirmOwnershipTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<(int companyId, Member owner, Member other, RedemptionConfirmation confirmation)> SeedAsync(AppDbContext db)
    {
        var company = new Company { Name = "Co", VatNumber = "VT", Email = "c@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var owner = new Member { CompanyId = company.Id, MobileNumber = "6911111111" };
        var other = new Member { CompanyId = company.Id, MobileNumber = "6922222222" };
        var reward = new RewardType { CompanyId = company.Id, Name = "Gift", PointsCost = 10, RewardKind = "Coupon" };
        db.AddRange(owner, other, reward);
        await db.SaveChangesAsync();

        // Already cancelled: a caller that gets past the ownership check reaches the engine,
        // which answers "InvalidStatus:Cancelled" without consuming an OTP or redeeming.
        var confirmation = new RedemptionConfirmation
        {
            CompanyId = company.Id, MemberId = owner.Id, RewardTypeId = reward.Id,
            MobileNumber = owner.MobileNumber, SmsSentAt = DateTime.UtcNow, Status = "Cancelled"
        };
        db.RedemptionConfirmations.Add(confirmation);
        await db.SaveChangesAsync();
        return (company.Id, owner, other, confirmation);
    }

    private static RedemptionsController CreateController(AppDbContext db, ClaimsPrincipal user)
    {
        var idempotency = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), idempotency, new FakeAuthService());
        return new RedemptionsController(db, engine, idempotency)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
    }

    private static ClaimsPrincipal Principal(string role, int companyId, int? memberId = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Role, role),
            new(ClaimTypes.NameIdentifier, "user-1"),
            new("companyId", companyId.ToString())
        };
        if (memberId.HasValue) claims.Add(new Claim("memberId", memberId.Value.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static string? ErrorOf(ActionResult<ApiResponse<RedemptionDto>> result) =>
        Assert.IsType<ApiResponse<object>>(Assert.IsType<BadRequestObjectResult>(result.Result).Value).ErrorMessage;

    [Fact]
    public async Task Member_CannotConfirm_AnotherMembersChallenge()
    {
        await using var db = CreateContext();
        var (companyId, _, other, confirmation) = await SeedAsync(db);
        var controller = CreateController(db, Principal("Member", companyId, other.Id));

        var result = await controller.Confirm(companyId, new ConfirmRedemptionRequest(confirmation.Id, "123456", null, "k1"));

        Assert.Equal("NotFound", ErrorOf(result));
    }

    [Fact]
    public async Task Member_CanConfirm_OwnChallenge()
    {
        await using var db = CreateContext();
        var (companyId, owner, _, confirmation) = await SeedAsync(db);
        var controller = CreateController(db, Principal("Member", companyId, owner.Id));

        var result = await controller.Confirm(companyId, new ConfirmRedemptionRequest(confirmation.Id, "123456", null, "k2"));

        Assert.Equal("InvalidStatus:Cancelled", ErrorOf(result));
    }

    [Fact]
    public async Task Operator_IsNotRestricted_ByMemberOwnership()
    {
        await using var db = CreateContext();
        var (companyId, _, _, confirmation) = await SeedAsync(db);
        var controller = CreateController(db, Principal("Operator", companyId));

        var result = await controller.Confirm(companyId, new ConfirmRedemptionRequest(confirmation.Id, "123456", null, "k3"));

        Assert.Equal("InvalidStatus:Cancelled", ErrorOf(result));
    }
}
