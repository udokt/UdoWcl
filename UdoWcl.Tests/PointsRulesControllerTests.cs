using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class PointsRulesControllerTests
{
    [Fact]
    public async Task Update_NullExcludedStoreIds_LeavesExistingList()
    {
        await using var db = CreateContext();
        var (company, store, rule) = await SeedRuleWithExclusionAsync(db);
        var controller = CreateController(db);

        var result = await controller.Update(company.Id, rule.Id, Request(excludedStoreIds: null));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal([store.Id], await db.PointsRuleExcludedStores.Select(e => e.StoreId).ToListAsync());
        Assert.False(await db.AuditLogs.AnyAsync());
    }

    [Fact]
    public async Task Update_EmptyExcludedStoreIds_ClearsListAndWritesAudit()
    {
        await using var db = CreateContext();
        var (company, store, rule) = await SeedRuleWithExclusionAsync(db);
        var controller = CreateController(db);

        var result = await controller.Update(company.Id, rule.Id, Request(excludedStoreIds: []));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.False(await db.PointsRuleExcludedStores.AnyAsync());
        var audit = await db.AuditLogs.SingleAsync();
        Assert.Equal("Update", audit.Action);
        Assert.Equal(nameof(PointsRule), audit.EntityName);
        Assert.Equal(rule.Id.ToString(), audit.EntityId);
        Assert.Contains(store.Id.ToString(), audit.OldValues);
        Assert.Contains("[]", audit.NewValues);
    }

    [Fact]
    public async Task Update_RejectsStoreFromAnotherCompany()
    {
        await using var db = CreateContext();
        var (company, store, rule) = await SeedRuleWithExclusionAsync(db);
        var other = new Company { Name = "Other", VatNumber = "VO", Email = "o@x", Phone = "po" };
        db.Companies.Add(other);
        await db.SaveChangesAsync();
        var foreign = NewStore(other.Id, "Foreign");
        db.Stores.Add(foreign);
        await db.SaveChangesAsync();
        var controller = CreateController(db);

        var result = await controller.Update(company.Id, rule.Id, Request(excludedStoreIds: [foreign.Id]));

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var body = Assert.IsType<ApiResponse<object>>(bad.Value);
        Assert.Equal("StoreNotInCompany", body.ErrorMessage);
        Assert.Equal([store.Id], await db.PointsRuleExcludedStores.Select(e => e.StoreId).ToListAsync());
    }

    [Fact]
    public async Task Create_DedupesStoreIds()
    {
        await using var db = CreateContext();
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var store = NewStore(company.Id, "One");
        db.Stores.Add(store);
        await db.SaveChangesAsync();
        var controller = CreateController(db);

        var result = await controller.Create(company.Id, Request(excludedStoreIds: [store.Id, store.Id]));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(1, await db.PointsRuleExcludedStores.CountAsync());
    }

    private static SavePointsRuleRequest Request(List<int>? excludedStoreIds) =>
        new("rule", null, "PerLitre", null, null, ExcludedStoreIds: excludedStoreIds);

    private static PointsRulesController CreateController(AppDbContext db)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "op-1"), new Claim(ClaimTypes.Role, "Operator")],
            "TestAuth"));
        return new PointsRulesController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = user }
            }
        };
    }

    private static async Task<(Company company, Store store, PointsRule rule)> SeedRuleWithExclusionAsync(AppDbContext db)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var store = NewStore(company.Id, "Keep");
        db.Stores.Add(store);
        await db.SaveChangesAsync();
        var rule = new PointsRule
        {
            CompanyId = company.Id,
            Name = "rule",
            TriggerType = "PerLitre",
            IsActive = true,
            ExcludedStores = [new PointsRuleExcludedStore { StoreId = store.Id }]
        };
        db.PointsRules.Add(rule);
        await db.SaveChangesAsync();
        return (company, store, rule);
    }

    private static Store NewStore(int companyId, string name) => new()
    {
        CompanyId = companyId,
        BusinessName = name,
        VatNumber = name,
        ZipCode = "12345",
        Address = "Addr",
        City = "City",
        Region = "Region",
        Phone = "2100000000",
        Email = name + "@x"
    };

    private static AppDbContext CreateContext()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new SqliteAppDbContext(options, connection);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class SqliteAppDbContext(DbContextOptions<AppDbContext> options, Microsoft.Data.Sqlite.SqliteConnection connection)
        : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<Member>()
                .Property(m => m.Version)
                .HasColumnName("Version")
                .ValueGeneratedNever();
        }

        public override void Dispose()
        {
            base.Dispose();
            connection.Dispose();
        }

        public override ValueTask DisposeAsync()
        {
            var result = base.DisposeAsync();
            connection.Dispose();
            return result;
        }
    }
}
