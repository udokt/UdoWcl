using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Infrastructure;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

/// <summary>
/// One company must never read or change another company's data: neither by putting the other
/// company in the route, nor by using its own company with the other company's record ids.
/// </summary>
public class CompanyIsolationTests
{
    // ── Route guard ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Operator", "1", null)]
    [InlineData("Operator", "2", 403)]
    [InlineData("Operator", "", 403)]
    [InlineData("Operator", null, 403)]
    [InlineData("CashierPos", "2", 403)]
    [InlineData("Accounts", "2", 403)]
    [InlineData("Member", "1", null)]
    [InlineData("Member", "2", 403)]
    [InlineData("Member", null, 403)]
    [InlineData("PlatformAdmin", null, null)]
    public void Filter_AllowsOnlyTheCallersCompany(string role, string? companyClaim, int? expectedStatus)
    {
        var context = FilterContext(Principal(role, companyClaim), routeCompanyId: "1");

        new CompanyAccessFilter().OnAuthorization(context);

        Assert.Equal(expectedStatus, (context.Result as ObjectResult)?.StatusCode);
    }

    [Fact]
    public void Filter_Returns401_WhenNotSignedIn()
    {
        var context = FilterContext(new ClaimsPrincipal(new ClaimsIdentity()), routeCompanyId: "1");

        new CompanyAccessFilter().OnAuthorization(context);

        Assert.IsType<UnauthorizedObjectResult>(context.Result);
    }

    [Fact]
    public void Filter_SkipsAnonymousEndpoints_AndRoutesWithoutACompany()
    {
        var anonymous = FilterContext(new ClaimsPrincipal(new ClaimsIdentity()), "1", new AllowAnonymousAttribute());
        var noCompany = FilterContext(Principal("Operator", "2"), routeCompanyId: null);

        new CompanyAccessFilter().OnAuthorization(anonymous);
        new CompanyAccessFilter().OnAuthorization(noCompany);

        Assert.Null(anonymous.Result);
        Assert.Null(noCompany.Result);
    }

    [Fact]
    public void EveryCompanyAction_HasTheCompanyInItsRoute_AndUsesIt()
    {
        var problems = new List<string>();
        foreach (var (controller, action) in Actions())
        {
            var inRoute = HasCompanyRoute(controller, action);
            var inParameters = action.GetParameters().Any(p => p.Name == CompanyAccessFilter.RouteKey);
            // Login endpoints name the company before the caller has a token.
            if (inRoute != inParameters && controller != typeof(AuthController))
                problems.Add($"{controller.Name}.{action.Name}: route={inRoute}, parameter={inParameters}");
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void OnlyKnownCompanyActions_AreAnonymous()
    {
        var anonymous = Actions()
            .Where(a => a.Controller != typeof(PublicController)
                && HasCompanyRoute(a.Controller, a.Action) && IsAnonymous(a.Controller, a.Action))
            .Select(a => $"{a.Controller.Name}.{a.Action.Name}");

        Assert.Equal(["MembersController.Register"], anonymous);
    }

    // ── Record ids of another company ────────────────────────────────────────────────

    [Fact]
    public async Task MemberService_TreatsAnotherCompanysMember_AsMissing()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        var service = CreateMemberService(db);
        var id = theirs.Member.Id;

        Assert.Null(await service.GetByIdAsync(mine.CompanyId, id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.UpdateAsync(mine.CompanyId, id, new UpdateMemberRequest("X", "Y", null, null, null, null, null)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.DeactivateAsync(mine.CompanyId, id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.PatchLimitOverrideAsync(mine.CompanyId, id, true));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.RequestDeletionAsync(mine.CompanyId, id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.CancelDeletionAsync(mine.CompanyId, id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.HardDeleteAsync(mine.CompanyId, id));

        var untouched = await db.Members.AsNoTracking().SingleAsync(m => m.Id == id);
        Assert.True(untouched.IsActive);
        Assert.False(untouched.BypassDailyReceiptLimit);
        Assert.False(untouched.IsPendingDeletion);
        Assert.Null(untouched.FirstName);
    }

    [Fact]
    public async Task Register_RejectsAnotherCompanysStore()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        var service = CreateMemberService(db);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterAsync(mine.CompanyId,
            new RegisterMemberRequest("6900000099", "000000", "A", "B", null, null, null, null, null, theirs.Store.Id)));

        Assert.Equal("StoreNotInCompany", ex.Message);
        Assert.False(await db.Members.AnyAsync(m => m.MobileNumber == "6900000099"));
    }

    [Fact]
    public async Task StoreService_TreatsAnotherCompanysStore_AsMissing()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        var service = new StoreService(db);
        var storeId = theirs.Store.Id;

        Assert.Null(await service.GetByIdAsync(mine.CompanyId, storeId));
        Assert.Empty(await service.GetTaxMachinesAsync(mine.CompanyId, storeId));
        Assert.Null(await service.GetGroupByIdAsync(mine.CompanyId, theirs.Group.Id));
        await service.RemoveStoreFromGroupAsync(storeId, theirs.Group.Id, mine.CompanyId);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.GetStatsAsync(mine.CompanyId, storeId));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.AddTaxMachineAsync(mine.CompanyId, storeId, new CreateTaxMachineRequest("NEW-SERIAL")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.RemoveTaxMachineAsync(mine.CompanyId, theirs.Serial));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.DeleteGroupAsync(mine.CompanyId, theirs.Group.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.DeleteAsync(mine.CompanyId, storeId));

        Assert.True(await db.Stores.AnyAsync(s => s.Id == storeId));
        Assert.True(await db.StoreGroups.AnyAsync(g => g.Id == theirs.Group.Id));
        Assert.True(await db.StoreStoreGroups.AnyAsync(g => g.StoreId == storeId));
        Assert.Equal([theirs.Serial], await db.TaxMachines.Where(t => t.StoreId == storeId).Select(t => t.SerialNumber).ToListAsync());

        // The owner still can.
        Assert.NotNull(await service.GetByIdAsync(theirs.CompanyId, storeId));
        Assert.Single(await service.GetTaxMachinesAsync(theirs.CompanyId, storeId));
        await service.RemoveTaxMachineAsync(theirs.CompanyId, theirs.Serial);
        Assert.False(await db.TaxMachines.AnyAsync(t => t.SerialNumber == theirs.Serial));
    }

    [Fact]
    public async Task ReceiptService_HidesAnotherCompanysPoints()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        db.MemberTransactions.Add(new MemberTransaction
        {
            MemberId = theirs.Member.Id, TransactionKind = "ManualAdjustment", Points = 50, Notes = "n"
        });
        await db.SaveChangesAsync();
        var idempotency = new IdempotencyService(db);
        var service = new ReceiptService(db, new QrSelector(null!), CreateEngine(db), idempotency,
            new SpecialOfferEngine(db, idempotency));

        var hidden = await service.GetTransactionsAsync(theirs.Member.Id, mine.CompanyId, 1, 10);
        var visible = await service.GetTransactionsAsync(theirs.Member.Id, theirs.CompanyId, 1, 10);

        Assert.Equal(0, hidden.TotalCount);
        Assert.Equal(1, visible.TotalCount);
        Assert.Empty(await service.ExportTransactionsAsync(theirs.Member.Id, mine.CompanyId));
        Assert.Empty(await service.GetByMemberAsync(mine.CompanyId, theirs.Member.Id));
        Assert.Equal(0, await service.GetBalanceAsync(mine.CompanyId, theirs.Member.Id));
        Assert.Equal(500, await service.GetBalanceAsync(theirs.CompanyId, theirs.Member.Id));
    }

    [Fact]
    public async Task ProfileLink_IsNotSent_ForAnotherCompanysMember()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        var sms = new FakeSmsSender();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["WebBaseUrl"] = "https://example.gr" }).Build();
        var service = new ProfileTokenService(db, sms, new ConsentService(db), new FixedActor(), configuration);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.CreateAndSendAsync(theirs.Member.Id, mine.CompanyId));

        Assert.False(await db.MemberProfileTokens.AnyAsync());
    }

    // ── Ids in the request body ──────────────────────────────────────────────────────

    [Fact]
    public async Task PointsRule_RejectsAnotherCompanysReferences()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        var controller = WithUser(new PointsRulesController(db), Principal("Operator", mine.CompanyId.ToString()));
        var valid = new SavePointsRuleRequest("rule", null, "PerEuro", null, null);

        Assert.Equal("MemberCategoryNotInCompany", ErrorOf((await controller.Create(mine.CompanyId,
            valid with { MemberCategoryId = theirs.Tier.Id })).Result));
        Assert.Equal("SchemeNotInCompany", ErrorOf((await controller.Create(mine.CompanyId,
            valid with { SchemeId = theirs.Scheme.Id })).Result));
        Assert.False(await db.PointsRules.AnyAsync());

        var own = await controller.Create(mine.CompanyId,
            valid with { MemberCategoryId = mine.Tier.Id, SchemeId = mine.Scheme.Id });
        Assert.IsType<OkObjectResult>(own.Result);
    }

    [Fact]
    public async Task RewardType_RejectsAnotherCompanysTier()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        var controller = WithUser(new RewardTypesController(db), Principal("Operator", mine.CompanyId.ToString()));

        var result = await controller.Create(mine.CompanyId,
            new SaveRewardTypeRequest("Gift", null, 10, MemberCategoryId: theirs.Tier.Id));

        Assert.Equal("MemberCategoryNotInCompany", ErrorOf(result.Result));
    }

    [Fact]
    public async Task Redemption_RejectsAnotherCompanysStore_WhenIssuedOrUsed()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        var reward = new RewardType { CompanyId = mine.CompanyId, Name = "Gift", PointsCost = 10, RewardKind = "Discount" };
        db.RewardTypes.Add(reward);
        await db.SaveChangesAsync();
        var engine = CreateEngine(db);

        var foreign = await engine.RedeemAsync(mine.CompanyId,
            new CreateRedemptionRequest(mine.Member.Id, reward.Id, theirs.Store.Id, "k1"), "op");
        Assert.Equal("StoreNotInCompany", foreign.error);
        Assert.Equal(500, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == mine.Member.Id)).TotalUsablePoints);

        var redemption = new Redemption
        {
            MemberId = mine.Member.Id, RewardTypeId = reward.Id, PointsSpent = 10, Status = "Issued", CouponCode = "CODE1"
        };
        db.Redemptions.Add(redemption);
        await db.SaveChangesAsync();

        Assert.Equal("StoreNotInCompany",
            (await engine.UseRedemptionAsync(mine.CompanyId, redemption.Id, theirs.Store.Id, "op")).error);
        Assert.True((await engine.UseRedemptionAsync(mine.CompanyId, redemption.Id, mine.Store.Id, "op")).success);
    }

    // ── Stored responses ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task StoredResponses_AreNotReplayed_ToAnotherCompanyOrMember()
    {
        await using var db = CreateContext();
        var (mine, theirs) = await SeedAsync(db);
        db.IdempotencyKeys.Add(new IdempotencyKey
        {
            Scope = "Redemption", Key = "shared", CompanyId = theirs.CompanyId, MemberId = theirs.Member.Id,
            ResponseStatusCode = 200, ResponsePayload = "{}"
        });
        await db.SaveChangesAsync();
        var idempotency = new IdempotencyService(db);
        var controller = WithUser(new RedemptionsController(db, CreateEngine(db), idempotency),
            Principal("Operator", mine.CompanyId.ToString()));

        var result = await controller.Create(mine.CompanyId,
            new CreateRedemptionRequest(mine.Member.Id, 1, null, "shared"));

        Assert.Equal("ConcurrentDuplicateKey", ErrorOf(result.Result));

        var key = await db.IdempotencyKeys.SingleAsync();
        Assert.True(key.BelongsTo(theirs.CompanyId));
        Assert.True(key.BelongsTo(theirs.CompanyId, theirs.Member.Id));
        Assert.False(key.BelongsTo(theirs.CompanyId, mine.Member.Id));
        Assert.False(key.BelongsTo(mine.CompanyId));
    }

    // ── Members looking up other members ─────────────────────────────────────────────

    [Fact]
    public async Task ByMobile_AMemberFindsOnlyThemselves()
    {
        await using var db = CreateContext();
        var (mine, _) = await SeedAsync(db);
        var other = new Member { CompanyId = mine.CompanyId, MobileNumber = "6900000050" };
        db.Members.Add(other);
        await db.SaveChangesAsync();
        MembersController As(ClaimsPrincipal user) =>
            WithUser(new MembersController(CreateMemberService(db), null!, null!, null!), user);
        var member = Principal("Member", mine.CompanyId.ToString(), mine.Member.Id);

        var self = await As(member).GetByMobile(mine.CompanyId, mine.Member.MobileNumber);
        var someoneElse = await As(member).GetByMobile(mine.CompanyId, other.MobileNumber);
        var unknown = await As(member).GetByMobile(mine.CompanyId, "6900000051");
        var staff = await As(Principal("CashierPos", mine.CompanyId.ToString())).GetByMobile(mine.CompanyId, other.MobileNumber);

        Assert.IsType<OkObjectResult>(self.Result);
        Assert.Equal(403, StatusOf(someoneElse.Result));
        Assert.Equal(403, StatusOf(unknown.Result));
        Assert.IsType<OkObjectResult>(staff.Result);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────

    private sealed record Tenant(
        int CompanyId, Member Member, Store Store, StoreGroup Group, string Serial, MemberCategory Tier, RewardScheme Scheme);

    private static async Task<(Tenant mine, Tenant theirs)> SeedAsync(AppDbContext db) =>
        (await SeedTenantAsync(db, "1"), await SeedTenantAsync(db, "2"));

    private static async Task<Tenant> SeedTenantAsync(AppDbContext db, string suffix)
    {
        var company = new Company { Name = $"Demo {suffix}", VatNumber = $"V{suffix}", Email = $"e{suffix}@example.gr", Phone = $"p{suffix}" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var member = new Member
        {
            CompanyId = company.Id, MobileNumber = $"690000000{suffix}", IsActive = true, ProfileCompleted = true,
            TotalUsablePoints = 500, LifeTimePoints = 500
        };
        var store = new Store
        {
            CompanyId = company.Id, BusinessName = $"Store {suffix}", VatNumber = $"S{suffix}", ZipCode = "12345",
            Address = "Addr", City = "City", Region = "Region", Phone = "2100000000", Email = $"s{suffix}@example.gr"
        };
        var group = new StoreGroup { CompanyId = company.Id, Name = $"Group {suffix}" };
        var tier = new MemberCategory { CompanyId = company.Id, Name = $"Tier {suffix}" };
        var scheme = new RewardScheme { CompanyId = company.Id, IsActive = true };
        db.AddRange(member, store, group, tier, scheme);
        await db.SaveChangesAsync();

        var serial = $"SERIAL-{suffix}";
        db.TaxMachines.Add(new TaxMachine { SerialNumber = serial, StoreId = store.Id });
        db.StoreStoreGroups.Add(new StoreStoreGroup { StoreId = store.Id, StoreGroupId = group.Id });
        await db.SaveChangesAsync();
        return new Tenant(company.Id, member, store, group, serial, tier, scheme);
    }

    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private static PointsEngine CreateEngine(AppDbContext db) =>
        new(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService());

    private static MemberService CreateMemberService(AppDbContext db) =>
        new(db, null!, CreateEngine(db), new ConsentService(db), new FixedActor());

    private sealed class FixedActor : IConsentActorAccessor
    {
        public ConsentActor Current => new(ConsentActorType.AppUser, "op", null);
    }

    private static ClaimsPrincipal Principal(string role, string? companyClaim, int? memberId = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role), new(ClaimTypes.NameIdentifier, "user-1") };
        if (companyClaim is not null) claims.Add(new Claim("companyId", companyClaim));
        if (memberId is not null) claims.Add(new Claim("memberId", memberId.Value.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static T WithUser<T>(T controller, ClaimsPrincipal user) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return controller;
    }

    private static AuthorizationFilterContext FilterContext(
        ClaimsPrincipal user, string? routeCompanyId, params object[] endpointMetadata)
    {
        var route = new RouteData();
        if (routeCompanyId is not null) route.Values[CompanyAccessFilter.RouteKey] = routeCompanyId;
        return new AuthorizationFilterContext(
            new ActionContext(new DefaultHttpContext { User = user }, route,
                new ActionDescriptor { EndpointMetadata = [.. endpointMetadata] }), []);
    }

    private static int? StatusOf(ActionResult? result) => Assert.IsAssignableFrom<ObjectResult>(result).StatusCode;

    private static string? ErrorOf(ActionResult? result)
    {
        var value = Assert.IsAssignableFrom<ObjectResult>(result).Value!;
        return (string?)value.GetType().GetProperty(nameof(ApiResponse<object>.ErrorMessage))!.GetValue(value);
    }

    private static IEnumerable<(Type Controller, MethodInfo Action)> Actions() =>
        from controller in typeof(CompanyAccessFilter).Assembly.GetTypes()
        where typeof(ControllerBase).IsAssignableFrom(controller) && !controller.IsAbstract
        from action in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        where action.GetCustomAttributes<HttpMethodAttribute>().Any()
        select (controller, action);

    private static bool HasCompanyRoute(Type controller, MethodInfo action) =>
        controller.GetCustomAttributes<RouteAttribute>().Select(r => r.Template)
            .Concat(action.GetCustomAttributes<HttpMethodAttribute>().Select(m => m.Template))
            .Any(t => t?.Contains("{" + CompanyAccessFilter.RouteKey, StringComparison.OrdinalIgnoreCase) == true);

    private static bool IsAnonymous(Type controller, MethodInfo action) =>
        controller.IsDefined(typeof(AllowAnonymousAttribute)) || action.IsDefined(typeof(AllowAnonymousAttribute));
}
