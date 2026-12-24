using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class UnsubscribeLinkServiceTests
{
    internal static IConfiguration Config(string? baseUrl = "https://api.example.test", string? jwtKey = "test-jwt-key-0123456789-0123456789-abcdef", string? signingKey = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ApiBaseUrl"] = baseUrl,
                ["Jwt:Key"] = jwtKey,
                ["Unsubscribe:SigningKey"] = signingKey
            })
            .Build();

    private static string TokenFrom(string url) => Uri.UnescapeDataString(url.Split("?t=")[1]);

    [Fact]
    public void Token_RoundTrips_ToSameMember()
    {
        var sut = new UnsubscribeLinkService(Config());
        var url = sut.BuildEmailUnsubscribeUrl(42)!;

        Assert.StartsWith("https://api.example.test/api/public/unsubscribe?t=", url);
        Assert.True(sut.TryValidateEmailToken(TokenFrom(url), out var memberId));
        Assert.Equal(42, memberId);
    }

    [Fact]
    public void Token_ForOneMember_CannotBeReusedForAnother()
    {
        var sut = new UnsubscribeLinkService(Config());
        var token = TokenFrom(sut.BuildEmailUnsubscribeUrl(42)!);
        var forged = "43" + token[token.IndexOf('.')..];

        Assert.False(sut.TryValidateEmailToken(forged, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("42")]
    [InlineData("42.")]
    [InlineData(".abc")]
    [InlineData("-1.abc")]
    [InlineData("42.!!!not-base64!!!")]
    [InlineData("42.AAAAAAAAAAAAAAAAAAAAAA")]
    public void MalformedOrUnsignedTokens_AreRejected(string? token)
    {
        var sut = new UnsubscribeLinkService(Config());
        Assert.False(sut.TryValidateEmailToken(token, out var memberId));
        Assert.Equal(0, memberId);
    }

    [Fact]
    public void Token_SignedWithDifferentKey_IsRejected()
    {
        var a = new UnsubscribeLinkService(Config(jwtKey: "key-A-0123456789-0123456789-0123456789"));
        var b = new UnsubscribeLinkService(Config(jwtKey: "key-B-0123456789-0123456789-0123456789"));

        Assert.False(b.TryValidateEmailToken(TokenFrom(a.BuildEmailUnsubscribeUrl(7)!), out _));
    }

    [Fact]
    public void DedicatedSigningKey_TakesPrecedenceOverJwtKey()
    {
        // Links must survive a JWT key rotation once a dedicated signing key is configured.
        var before = new UnsubscribeLinkService(Config(jwtKey: "old-jwt-0123456789-0123456789-0123", signingKey: "unsub-0123456789-0123456789-0123"));
        var after = new UnsubscribeLinkService(Config(jwtKey: "new-jwt-0123456789-0123456789-0123", signingKey: "unsub-0123456789-0123456789-0123"));

        Assert.True(after.TryValidateEmailToken(TokenFrom(before.BuildEmailUnsubscribeUrl(7)!), out var id));
        Assert.Equal(7, id);
    }

    [Fact]
    public void NoApiBaseUrl_ReturnsNullUrl()
    {
        var sut = new UnsubscribeLinkService(Config(baseUrl: null));
        Assert.Null(sut.BuildEmailUnsubscribeUrl(1));
    }

    // ── Endpoint ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Post_RevokesEmailConsent_ThroughConsentLedger()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        var (controller, links) = CreateController(db);
        var token = TokenFrom(links.BuildEmailUnsubscribeUrl(member.Id)!);

        var result = await controller.Unsubscribe(token, CancellationToken.None);

        Assert.Equal(200, Assert.IsType<ContentResult>(result).StatusCode);
        var reloaded = await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id);
        Assert.False(reloaded.ConsentEmail);
        Assert.NotNull(reloaded.EmailOptOutDate);
        Assert.True(reloaded.ConsentSms);   // other channels untouched

        var evt = await db.MemberConsentEvents.SingleAsync(e => e.MemberId == member.Id);
        Assert.Equal(ConsentSource.EmailUnsubscribe, evt.Source);
        Assert.Equal(ConsentActorType.Member, evt.ActorType);
        Assert.Equal("10.0.0.9", evt.IpAddress);
        Assert.Null(evt.PolicyVersion);
    }

    [Fact]
    public async Task Post_IsIdempotent_NoDuplicateConsentEvents()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        var (controller, links) = CreateController(db);
        var token = TokenFrom(links.BuildEmailUnsubscribeUrl(member.Id)!);

        await controller.Unsubscribe(token, CancellationToken.None);
        await controller.Unsubscribe(token, CancellationToken.None);

        Assert.Equal(1, await db.MemberConsentEvents.CountAsync(e => e.MemberId == member.Id));
    }

    [Fact]
    public async Task Get_OnlyShowsConfirmation_DoesNotRevoke()
    {
        // Mail scanners pre-fetch links; a GET must never change consent.
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        var (controller, links) = CreateController(db);
        var token = TokenFrom(links.BuildEmailUnsubscribeUrl(member.Id)!);

        var result = await controller.Confirm(token);

        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal(200, content.StatusCode);
        Assert.Contains("method=\"post\"", content.Content);
        Assert.True((await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id)).ConsentEmail);
        Assert.False(await db.MemberConsentEvents.AnyAsync());
    }

    [Fact]
    public async Task Post_InvalidToken_Returns400_AndChangesNothing()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        var (controller, _) = CreateController(db);

        var result = await controller.Unsubscribe($"{member.Id}.AAAAAAAAAAAAAAAAAAAAAA", CancellationToken.None);

        Assert.Equal(400, Assert.IsType<ContentResult>(result).StatusCode);
        Assert.True((await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id)).ConsentEmail);
    }

    [Fact]
    public async Task Post_UnknownMember_ReturnsSameSuccessPage()
    {
        await using var db = CreateContext();
        var (controller, links) = CreateController(db);

        var result = await controller.Unsubscribe(TokenFrom(links.BuildEmailUnsubscribeUrl(99999)!), CancellationToken.None);

        Assert.Equal(200, Assert.IsType<ContentResult>(result).StatusCode);
    }

    private static (UnsubscribeController controller, UnsubscribeLinkService links) CreateController(AppDbContext db)
    {
        var links = new UnsubscribeLinkService(Config());
        var controller = new UnsubscribeController(
            db,
            new ConsentService(db),
            new FixedActorAccessor(new ConsentActor(ConsentActorType.System, null, "10.0.0.9")),
            links,
            NullLogger<UnsubscribeController>.Instance);
        return (controller, links);
    }

    private sealed class FixedActorAccessor(ConsentActor actor) : IConsentActorAccessor
    {
        public ConsentActor Current => actor;
    }

    private static async Task<Member> AddMemberAsync(AppDbContext db)
    {
        var company = new Company { Name = "Co", VatNumber = "V1", Email = "co@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6911130001",
            Email = "m@test.local",
            ConsentEmail = true,
            ConsentSms = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return member;
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }
}
