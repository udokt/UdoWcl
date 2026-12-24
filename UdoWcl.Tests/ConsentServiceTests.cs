using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using Xunit;

namespace UdoWcl.Tests;

/// <summary>
/// Covers the consent primitive directly: the flags, the opt-out timestamps and the append-only
/// history must always move together, because a consent state the trail cannot explain is exactly
/// the failure this table exists to prevent.
/// </summary>
public class ConsentServiceTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<Member> AddMemberAsync(AppDbContext db, bool sms = false, bool email = false, bool viber = false)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6900000000",
            ConsentSms = sms,
            ConsentEmail = email,
            ConsentViber = viber
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    [Fact]
    public async Task ApplyAsync_NullChannel_LeavesThatChannelUntouched()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db, sms: true, email: true);
        var service = new ConsentService(db);

        await service.ApplyAsync(member, new ConsentDecision
        {
            Sms = false,
            Source = ConsentSource.MemberSelfService
        });
        await db.SaveChangesAsync();

        Assert.False(member.ConsentSms);
        Assert.True(member.ConsentEmail);
        Assert.NotNull(member.SmsOptOutDate);
        Assert.Null(member.EmailOptOutDate);
        Assert.Single(await db.MemberConsentEvents.ToListAsync());
    }

    [Fact]
    public async Task ApplyAsync_ReOptIn_AdvancesConsentDate_AndKeepsPriorOptOutDate()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db, sms: true);
        var service = new ConsentService(db);

        await service.ApplyAsync(member, new ConsentDecision { Sms = false, Source = ConsentSource.MemberSelfService });
        await db.SaveChangesAsync();
        var optOutAt = member.SmsOptOutDate;

        await service.ApplyAsync(member, new ConsentDecision { Sms = true, Source = ConsentSource.MemberSelfService });
        await db.SaveChangesAsync();

        Assert.True(member.ConsentSms);
        Assert.NotNull(member.ConsentDate);
        // The opt-out timestamp records the most recent withdrawal and is not erased by re-consent;
        // the ordered event trail is what distinguishes past from present.
        Assert.Equal(optOutAt, member.SmsOptOutDate);

        var events = await db.MemberConsentEvents.OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.False(events[0].Granted);
        Assert.True(events[1].Granted);
    }

    [Fact]
    public async Task ApplyAsync_BackdatedImport_DoesNotMoveConsentDateBackwards()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        var service = new ConsentService(db);

        var recent = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await service.ApplyAsync(member, new ConsentDecision { Sms = true, OccurredAt = recent, Source = ConsentSource.MemberSelfService });
        await service.ApplyAsync(member, new ConsentDecision
        {
            Email = true,
            OccurredAt = new DateTime(2020, 5, 5, 0, 0, 0, DateTimeKind.Utc),
            Source = ConsentSource.Migration,
            CapturePolicyVersion = false
        });
        await db.SaveChangesAsync();

        Assert.Equal(recent, member.ConsentDate);
    }

    [Fact]
    public async Task ApplyAsync_MigrationSource_NeverStampsPolicyVersion()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        db.LegalDocuments.Add(new LegalDocument
        {
            Slug = ConsentService.PolicyDocumentSlug,
            Title = "Terms",
            HtmlContent = "<p/>",
            Version = "v9"
        });
        await db.SaveChangesAsync();
        var service = new ConsentService(db);

        await service.ApplyAsync(member, new ConsentDecision
        {
            Sms = true,
            Source = ConsentSource.Migration,
            ActorType = ConsentActorType.System,
            CapturePolicyVersion = false,
            RecordUnchanged = true
        });
        await db.SaveChangesAsync();

        var evt = await db.MemberConsentEvents.SingleAsync();
        Assert.Null(evt.PolicyVersion);
        Assert.Null(evt.PolicyDocumentSlug);
    }

    [Fact]
    public async Task ApplyAsync_NormalizesNonUtcTimestampsForTimestamptz()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        var service = new ConsentService(db);

        await service.ApplyAsync(member, new ConsentDecision
        {
            Sms = false,
            OccurredAt = new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Unspecified),
            Source = ConsentSource.Migration,
            CapturePolicyVersion = false,
            RecordUnchanged = true
        });
        await db.SaveChangesAsync();

        var evt = await db.MemberConsentEvents.SingleAsync();
        Assert.Equal(DateTimeKind.Utc, evt.OccurredAt.Kind);
        Assert.Equal(DateTimeKind.Utc, member.SmsOptOutDate!.Value.Kind);
    }

    [Fact]
    public async Task GetHistoryAsync_IsScopedToCompany()
    {
        await using var db = CreateContext();
        var member = await AddMemberAsync(db);
        var service = new ConsentService(db);

        await service.ApplyAsync(member, new ConsentDecision { Sms = true, Source = ConsentSource.MemberSelfService });
        await db.SaveChangesAsync();

        Assert.Single(await service.GetHistoryAsync(member.CompanyId, member.Id));
        Assert.Empty(await service.GetHistoryAsync(member.CompanyId + 999, member.Id));
    }
}
