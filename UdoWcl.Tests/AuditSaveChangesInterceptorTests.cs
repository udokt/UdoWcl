using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Infrastructure;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using System.Security.Claims;

namespace UdoWcl.Tests;

public class AuditSaveChangesInterceptorTests
{
    private const string UserId = "user-123";

    private static AppDbContext CreateContext(IHttpContextAccessor accessor)
    {
        var interceptor = new AuditSaveChangesInterceptor(
            accessor, NullLogger<AuditSaveChangesInterceptor>.Instance);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(interceptor)
            .ConfigureWarnings(w => w.Ignore(
                Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new AppDbContext(options);
    }

    private static IHttpContextAccessor AuthenticatedUser()
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, UserId)], "TestAuth");

        var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        return new HttpContextAccessor { HttpContext = httpContext };
    }

    private static IHttpContextAccessor NoHttpContext() => new HttpContextAccessor();

    [Fact]
    public async Task Update_ToRewardScheme_WritesAuditLogWithBeforeAndAfter()
    {
        await using var db = CreateContext(AuthenticatedUser());

        var scheme = new RewardScheme { CompanyId = 7, DefaultPointsPerLitre = 1.0m };
        db.RewardSchemes.Add(scheme);
        await db.SaveChangesAsync();

        scheme.DefaultPointsPerLitre = 1.2m;
        await db.SaveChangesAsync();

        var audit = Assert.Single(db.AuditLogs.ToList());
        Assert.Equal("Update", audit.Action);
        Assert.Equal(nameof(RewardScheme), audit.EntityName);
        Assert.Equal(scheme.Id.ToString(), audit.EntityId);
        Assert.Equal(7, audit.CompanyId);
        Assert.Equal(UserId, audit.UserId);

        var oldValues = JsonSerializer.Deserialize<JsonElement>(audit.OldValues!);
        var newValues = JsonSerializer.Deserialize<JsonElement>(audit.NewValues!);
        Assert.Equal(1.0m, oldValues.GetProperty("DefaultPointsPerLitre").GetDecimal());
        Assert.Equal(1.2m, newValues.GetProperty("DefaultPointsPerLitre").GetDecimal());
    }

    [Fact]
    public async Task Insert_IsNotAudited()
    {
        await using var db = CreateContext(AuthenticatedUser());

        db.RewardSchemes.Add(new RewardScheme { CompanyId = 1 });
        await db.SaveChangesAsync();

        Assert.Empty(db.AuditLogs.ToList());
    }

    [Fact]
    public async Task Delete_OfPointsRule_WritesAuditLogWithOriginalValues()
    {
        await using var db = CreateContext(AuthenticatedUser());

        var rule = new PointsRule
        {
            CompanyId = 3,
            Name = "summer",
            TriggerType = "PerLitre",
            Multiplier = 2m
        };
        db.PointsRules.Add(rule);
        await db.SaveChangesAsync();

        db.PointsRules.Remove(rule);
        await db.SaveChangesAsync();

        var audit = Assert.Single(db.AuditLogs.ToList());
        Assert.Equal("Delete", audit.Action);
        Assert.Equal(nameof(PointsRule), audit.EntityName);
        Assert.Equal(3, audit.CompanyId);
        Assert.Null(audit.NewValues);

        var oldValues = JsonSerializer.Deserialize<JsonElement>(audit.OldValues!);
        Assert.Equal("summer", oldValues.GetProperty("Name").GetString());
    }

    [Fact]
    public async Task MemberCategory_ThresholdChange_IsAudited()
    {
        await using var db = CreateContext(AuthenticatedUser());

        var category = new MemberCategory { CompanyId = 2, Name = "Gold", MinLifeTimePoints = 1000 };
        db.MemberCategories.Add(category);
        await db.SaveChangesAsync();

        category.MinLifeTimePoints = 500;
        await db.SaveChangesAsync();

        var audit = Assert.Single(db.AuditLogs.ToList());
        var oldValues = JsonSerializer.Deserialize<JsonElement>(audit.OldValues!);
        var newValues = JsonSerializer.Deserialize<JsonElement>(audit.NewValues!);
        Assert.Equal(1000, oldValues.GetProperty("MinLifeTimePoints").GetInt32());
        Assert.Equal(500, newValues.GetProperty("MinLifeTimePoints").GetInt32());
    }

    [Fact]
    public async Task HighVolumeEntities_AreNotAudited()
    {
        await using var db = CreateContext(AuthenticatedUser());

        var member = new Member { CompanyId = 1, MobileNumber = "6900000000" };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        member.TotalUsablePoints = 500;
        await db.SaveChangesAsync();

        Assert.Empty(db.AuditLogs.ToList());
    }

    [Fact]
    public async Task NoOpUpdate_DoesNotWriteAuditLog()
    {
        await using var db = CreateContext(AuthenticatedUser());

        var scheme = new RewardScheme { CompanyId = 1, DefaultPointsPerEuro = 1m };
        db.RewardSchemes.Add(scheme);
        await db.SaveChangesAsync();

        // Re-assigning the same value must not produce a row.
        scheme.DefaultPointsPerEuro = 1m;
        await db.SaveChangesAsync();

        Assert.Empty(db.AuditLogs.ToList());
    }

    [Fact]
    public async Task BackgroundJob_WithoutHttpContext_IsStampedAsSystem()
    {
        await using var db = CreateContext(NoHttpContext());

        var scheme = new RewardScheme { CompanyId = 1, ExpiryPolicy = "None" };
        db.RewardSchemes.Add(scheme);
        await db.SaveChangesAsync();

        scheme.ExpiryPolicy = "Rolling";
        await db.SaveChangesAsync();

        var audit = Assert.Single(db.AuditLogs.ToList());
        Assert.Equal("system", audit.UserId);
    }
}
