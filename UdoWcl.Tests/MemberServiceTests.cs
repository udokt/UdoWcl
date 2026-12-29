using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;
using Xunit;

namespace UdoWcl.Tests;

public class MemberServiceTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    // ExecuteDeleteAsync (used by MemberService.HardDeleteAsync) is not supported by the EF Core
    // InMemory provider, so that test uses a real SQLite in-memory database instead. The
    // connection must stay open for the lifetime of the context or the database is dropped.
    private static AppDbContext CreateSqliteContext()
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
                .HasColumnType("INTEGER")
                .ValueGeneratedNever()
                .IsConcurrencyToken(false);

            builder.Entity<SpecialOffer>()
                .Property(o => o.Version)
                .HasColumnName("Version")
                .HasColumnType("INTEGER")
                .ValueGeneratedNever()
                .IsConcurrencyToken(false);

            builder.Entity<SpecialOfferStore>()
                .Property(s => s.Version)
                .HasColumnName("Version")
                .HasColumnType("INTEGER")
                .ValueGeneratedNever()
                .IsConcurrencyToken(false);

            builder.Entity<SpecialOfferCoupon>()
                .Property(c => c.Version)
                .HasColumnName("Version")
                .HasColumnType("INTEGER")
                .ValueGeneratedNever()
                .IsConcurrencyToken(false);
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

    private static MemberService CreateService(AppDbContext db, ConsentActor? actor = null) =>
        new(db, new FakeEmailSender(),
            new PointsEngine(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService()),
            new ConsentService(db),
            new FakeConsentActorAccessor(actor ?? new ConsentActor(ConsentActorType.Member, null, "10.0.0.1")));

    private sealed class FakeConsentActorAccessor(ConsentActor actor) : IConsentActorAccessor
    {
        public ConsentActor Current => actor;
    }

    private static async Task<Company> AddCompanyAsync(AppDbContext db, string suffix = "1")
    {
        var company = new Company { Name = $"C{suffix}", VatNumber = $"V{suffix}", Email = $"e{suffix}@x", Phone = $"p{suffix}" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return company;
    }

    private static async Task AddActiveSchemeAsync(AppDbContext db, int companyId, bool isActive = true)
    {
        db.RewardSchemes.Add(new RewardScheme { CompanyId = companyId, IsActive = isActive });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task RegisterAsync_ByStaff_Throws_WhenNoActiveScheme()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        // Company exists but no active reward scheme has been configured.
        var service = CreateService(db, new ConsentActor(ConsentActorType.AppUser, "user-7", "10.0.0.9"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegisterAsync(company.Id,
                new RegisterMemberRequest("6900000020", "000000", "A", "B", null, null, null, null, null, null,
                    "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false)));
        Assert.Equal("Scheme inactive", ex.Message);
        Assert.Empty(await db.Members.Where(m => m.CompanyId == company.Id).ToListAsync());
    }

    [Fact]
    public async Task RegisterAsync_ByStaff_Throws_WhenSchemeInactive()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        await AddActiveSchemeAsync(db, company.Id, isActive: false);
        var service = CreateService(db, new ConsentActor(ConsentActorType.AppUser, "user-7", "10.0.0.9"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegisterAsync(company.Id,
                new RegisterMemberRequest("6900000021", "000000", "A", "B", null, null, null, null, null, null,
                    "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false)));
        Assert.Equal("Scheme inactive", ex.Message);
    }

    [Fact]
    public async Task RegisterAsync_ByStaff_Succeeds_WhenSchemeActive()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        await AddActiveSchemeAsync(db, company.Id);
        var service = CreateService(db, new ConsentActor(ConsentActorType.AppUser, "user-7", "10.0.0.9"));

        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000022", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        Assert.NotNull(await db.Members.FindAsync(registered.Id));
    }

    [Fact]
    public async Task RegisterAsync_SelfService_Succeeds_EvenWhenNoActiveScheme()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        // Default CreateService actor is Member (self-service) — must not be blocked.
        var service = CreateService(db);

        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000023", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        Assert.NotNull(await db.Members.FindAsync(registered.Id));
    }

    [Fact]
    public async Task RegisterAsync_CreatesMember_AndAwardsWelcomeBonus()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);

        var req = new RegisterMemberRequest("6900000000", "000000", "Nick", "Doe", null, null, null, null, null, null, "App", false, false, false);

        var detail = await service.RegisterAsync(company.Id, req);

        Assert.Equal("6900000000", detail.MobileNumber);
        Assert.Equal(50, detail.TotalUsablePoints);
        Assert.Equal(50, detail.LifeTimePoints);

        var stored = await db.Members.SingleAsync(m => m.MobileNumber == "6900000000");
        Assert.Equal(50, stored.TotalUsablePoints);
        var txn = await db.MemberTransactions.SingleAsync(t => t.MemberId == stored.Id);
        Assert.Equal("WelcomeBonus", txn.TransactionKind);
        Assert.Equal(50, txn.Points);
    }

    [Fact]
    public async Task RegisterAsync_Throws_WhenMobileAlreadyRegistered()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var req = new RegisterMemberRequest("6900000001", "000000", "A", "B", null, null, null, null, null, null, "App", false, false, false);

        await service.RegisterAsync(company.Id, req);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterAsync(company.Id, req));
    }

    [Fact]
    public async Task UpdateAsync_UpdatesFieldsAndProfileCompleted()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000002", "000000", null, null, null, null, null, null, null, null, "App", false, false, false));

        Assert.False((await service.GetByIdAsync(company.Id, registered.Id))!.ProfileCompleted);

        var update = new UpdateMemberRequest("Jane", "Roe", "jane@example.com", null, null, null, null, false, false, false);
        await service.UpdateAsync(company.Id, registered.Id, update);

        var updated = await service.GetByIdAsync(company.Id, registered.Id);
        Assert.Equal("Jane", updated!.FirstName);
        Assert.Equal("jane@example.com", updated.Email);
        Assert.True(updated.ProfileCompleted);
    }

    [Fact]
    public async Task DeactivateAsync_SetsIsActiveFalse()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000003", "000000", "A", "B", null, null, null, null, null, null, "App", false, false, false));

        await service.DeactivateAsync(company.Id, registered.Id);

        var member = await db.Members.FindAsync(registered.Id);
        Assert.False(member!.IsActive);
    }

    [Fact]
    public async Task RequestDeletionAsync_MarksPendingDeletion_AndThrowsIfAlreadyPending()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000004", "000000", "A", "B", null, null, null, null, null, null, "App", false, false, false));

        await service.RequestDeletionAsync(company.Id, registered.Id);

        var member = await db.Members.FindAsync(registered.Id);
        Assert.True(member!.IsPendingDeletion);
        Assert.False(member.IsActive);
        Assert.NotNull(member.DeletionScheduledFor);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RequestDeletionAsync(company.Id, registered.Id));
    }

    [Fact]
    public async Task CancelDeletionAsync_RestoresMember()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000005", "000000", "A", "B", null, null, null, null, null, null, "App", false, false, false));
        await service.RequestDeletionAsync(company.Id, registered.Id);

        await service.CancelDeletionAsync(company.Id, registered.Id);

        var member = await db.Members.FindAsync(registered.Id);
        Assert.True(member!.IsActive);
        Assert.False(member.IsPendingDeletion);
        Assert.Null(member.DeletionScheduledFor);
    }

    [Fact]
    public async Task CancelDeletionAsync_Throws_WhenNotPending()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000006", "000000", "A", "B", null, null, null, null, null, null, "App", false, false, false));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CancelDeletionAsync(company.Id, registered.Id));
    }

    [Fact]
    public async Task HardDeleteAsync_RemovesMember()
    {
        await using var db = CreateSqliteContext();
        var company = await AddCompanyAsync(db);
        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000007", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        await service.HardDeleteAsync(company.Id, member.Id);

        Assert.Null(await db.Members.FindAsync(member.Id));
    }

    [Fact]
    public async Task HardDeleteAsync_RemovesMember_WithRelatedRecords()
    {
        // Regression: SpecialOfferCoupon.QualifyingReceipt is Restrict, so coupons must be
        // deleted before receipts. A typical member also has consent, welcome points, tokens.
        await using var db = CreateSqliteContext();
        var company = await AddCompanyAsync(db);

        var store = new Store
        {
            CompanyId = company.Id,
            BusinessName = "Station",
            VatNumber = "S1",
            ZipCode = "11111",
            Address = "1 Fuel Ave",
            City = "Athens",
            Region = "Attica",
            Phone = "2101111111",
            Email = "store@test.local"
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();

        var serial = "TM-HD-1";
        db.TaxMachines.Add(new TaxMachine { SerialNumber = serial, StoreId = store.Id });
        await db.SaveChangesAsync();

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000007", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        db.MemberConsentEvents.Add(new MemberConsentEvent
        {
            MemberId = member.Id,
            CompanyId = company.Id,
            Channel = ConsentChannel.Sms,
            Granted = true,
            Source = ConsentSource.Registration,
            ActorType = ConsentActorType.Member
        });
        db.MemberTransactions.Add(new MemberTransaction
        {
            MemberId = member.Id,
            TransactionKind = "WelcomeBonus",
            Points = 50
        });
        db.PointsExpiries.Add(new PointsExpiry
        {
            MemberId = member.Id,
            Points = 50,
            ExpiresAt = DateTime.UtcNow.AddMonths(12)
        });
        db.MemberRefreshTokens.Add(new MemberRefreshToken
        {
            MemberId = member.Id,
            TokenHash = "hash-hard-delete",
            ExpiresAt = DateTime.UtcNow.AddDays(30)
        });
        db.MemberProfileTokens.Add(new MemberProfileToken
        {
            MemberId = member.Id,
            CompanyId = company.Id
        });
        db.MemberTierHistories.Add(new MemberTierHistory
        {
            MemberId = member.Id,
            CompanyId = company.Id,
            Reason = "WelcomeBonus"
        });
        db.ContentInteractions.Add(new ContentInteraction
        {
            CompanyId = company.Id,
            MemberId = member.Id,
            ContentType = ContentInteractionType.Promotion,
            ContentId = 1,
            EventType = ContentInteractionEventType.Impression
        });
        db.IdempotencyKeys.Add(new IdempotencyKey
        {
            Scope = "ReceiptScan",
            Key = "hd-1",
            MemberId = member.Id,
            CompanyId = company.Id,
            ResponseStatusCode = 200
        });
        db.PendingReceipts.Add(new PendingReceipt
        {
            QrUrl = "https://example.test/qr/hd-1",
            MemberId = member.Id,
            Status = "Pending"
        });

        var receipt = new Receipt
        {
            Id = "R-HD-1",
            MemberId = member.Id,
            StoreId = store.Id,
            TaxMachineSerial = serial,
            TotalValue = 50m,
            Litres = 35,
            ReceiptDateTime = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            Lines = [new ReceiptLine { LineNumber = 1, Quantity = 1m, GrossAmount = 50m }]
        };
        db.Receipts.Add(receipt);

        var offer = new SpecialOffer
        {
            CompanyId = company.Id,
            Name = "Coffee",
            ProductName = "Coffee",
            CashPrice = 2m,
            TriggerType = "MinLitres",
            TriggerThreshold = 30m
        };
        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync();

        db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
        {
            SpecialOfferId = offer.Id,
            MemberId = member.Id,
            StoreId = store.Id,
            QualifyingReceiptId = receipt.Id,
            CycleKey = $"{member.Id}:{store.Id}:{receipt.Id}",
            ProductNameSnapshot = "Coffee",
            CashPriceSnapshot = 2m,
            Status = "Issued"
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        await service.HardDeleteAsync(company.Id, member.Id);

        Assert.Null(await db.Members.FindAsync(member.Id));
        Assert.Empty(await db.Receipts.Where(r => r.Id == receipt.Id).ToListAsync());
        Assert.Empty(await db.ReceiptLines.AsNoTracking().ToListAsync());
        Assert.Empty(await db.SpecialOfferCoupons.Where(c => c.MemberId == member.Id).ToListAsync());
        Assert.Empty(await db.MemberConsentEvents.Where(c => c.MemberId == member.Id).ToListAsync());
        Assert.Empty(await db.MemberTransactions.Where(t => t.MemberId == member.Id).ToListAsync());
        Assert.Empty(await db.MemberRefreshTokens.Where(t => t.MemberId == member.Id).ToListAsync());
        Assert.Empty(await db.ContentInteractions.Where(c => c.MemberId == member.Id).ToListAsync());
    }

    [Fact]
    public async Task RegisterAsync_RecordsDeclaredConsentOnEveryChannel_IncludingRefusals()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);

        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000010", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        var events = await db.MemberConsentEvents.Where(e => e.MemberId == registered.Id).ToListAsync();
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal(ConsentSource.Registration, e.Source));
        Assert.All(events, e => Assert.Equal(company.Id, e.CompanyId));
        Assert.True(events.Single(e => e.Channel == ConsentChannel.Sms).Granted);
        Assert.False(events.Single(e => e.Channel == ConsentChannel.Email).Granted);

        var member = await db.Members.FindAsync(registered.Id);
        Assert.NotNull(member!.ConsentDate);
    }

    [Fact]
    public async Task UpdateAsync_OptOut_PopulatesChannelOptOutDate_AndWritesEvent()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000011", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: true, ConsentViber: true));

        await service.UpdateAsync(company.Id, registered.Id,
            new UpdateMemberRequest("A", "B", null, null, null, null, null,
                ConsentSms: false, ConsentEmail: true, ConsentViber: true));

        var member = await db.Members.FindAsync(registered.Id);
        Assert.False(member!.ConsentSms);
        Assert.NotNull(member.SmsOptOutDate);
        // Untouched channels must not acquire an opt-out timestamp.
        Assert.Null(member.EmailOptOutDate);
        Assert.Null(member.ViberOptOutDate);

        var optOut = await db.MemberConsentEvents
            .SingleAsync(e => e.MemberId == registered.Id && e.Source == ConsentSource.MemberSelfService);
        Assert.Equal(ConsentChannel.Sms, optOut.Channel);
        Assert.False(optOut.Granted);
        Assert.Equal("10.0.0.1", optOut.IpAddress);
    }

    [Fact]
    public async Task UpdateAsync_WritesNoEvent_WhenConsentUnchanged()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000012", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        await service.UpdateAsync(company.Id, registered.Id,
            new UpdateMemberRequest("Jane", "Roe", null, null, null, null, null,
                ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        // Only the three registration events; an unrelated profile edit must not pad the trail.
        var events = await db.MemberConsentEvents.Where(e => e.MemberId == registered.Id).ToListAsync();
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal(ConsentSource.Registration, e.Source));
    }

    [Fact]
    public async Task UpdateAsync_ByStaff_IsAttributedToOperator()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        await AddActiveSchemeAsync(db, company.Id);
        var service = CreateService(db, new ConsentActor(ConsentActorType.AppUser, "user-42", "10.0.0.9"));
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000013", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        await service.UpdateAsync(company.Id, registered.Id,
            new UpdateMemberRequest("A", "B", null, null, null, null, null,
                ConsentSms: false, ConsentEmail: false, ConsentViber: false));

        var evt = await db.MemberConsentEvents
            .SingleAsync(e => e.MemberId == registered.Id && e.Source == ConsentSource.Operator);
        Assert.Equal(ConsentActorType.AppUser, evt.ActorType);
        Assert.Equal("user-42", evt.ActorUserId);
    }

    [Fact]
    public async Task RequestDeletionAsync_RevokesAllChannels_WithTimestampsAndAudit()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000014", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: true, ConsentViber: true));

        await service.RequestDeletionAsync(company.Id, registered.Id);

        var member = await db.Members.FindAsync(registered.Id);
        Assert.False(member!.ConsentSms);
        Assert.False(member.ConsentEmail);
        Assert.False(member.ConsentViber);
        Assert.NotNull(member.SmsOptOutDate);
        Assert.NotNull(member.EmailOptOutDate);
        Assert.NotNull(member.ViberOptOutDate);

        var revocations = await db.MemberConsentEvents
            .Where(e => e.MemberId == registered.Id && e.Source == ConsentSource.AccountDeletion)
            .ToListAsync();
        Assert.Equal(3, revocations.Count);
        Assert.All(revocations, e => Assert.False(e.Granted));
    }

    [Fact]
    public async Task RegisterAsync_StampsPolicyVersionInForce()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        db.LegalDocuments.Add(new LegalDocument
        {
            Slug = ConsentService.PolicyDocumentSlug,
            Title = "Terms",
            HtmlContent = "<p/>",
            Version = "Ιανουάριος 2026"
        });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000015", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        var evt = await db.MemberConsentEvents.FirstAsync(e => e.MemberId == registered.Id);
        Assert.Equal(ConsentService.PolicyDocumentSlug, evt.PolicyDocumentSlug);
        Assert.Equal("Ιανουάριος 2026", evt.PolicyVersion);
    }

    [Fact]
    public async Task UpdateAsync_OmittedConsentFields_LeaveConsentUntouched()
    {
        // Regression: the mobile profile screen sends no consent fields. With a non-nullable
        // default of false that silently revoked every channel on each profile edit.
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000016", "000000", "A", "B", null, null, null, null, null, null,
                "App", ConsentSms: true, ConsentEmail: true, ConsentViber: true));

        await service.UpdateAsync(company.Id, registered.Id,
            new UpdateMemberRequest("Jane", "Roe", "jane@example.com", null, "Str 1", "Athens", "11111"));

        var member = await db.Members.FindAsync(registered.Id);
        Assert.True(member!.ConsentSms);
        Assert.True(member.ConsentEmail);
        Assert.True(member.ConsentViber);
        Assert.Null(member.SmsOptOutDate);

        var events = await db.MemberConsentEvents.Where(e => e.MemberId == registered.Id).ToListAsync();
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal(ConsentSource.Registration, e.Source));
    }

    [Fact]
    public async Task UpdateAsync_OmittedProfileFields_PreserveExistingBirthDateAndAddress()
    {
        // Regression (MOB-003): the mobile "communication preferences" screen only sends
        // name/email/consent. It must not null out birth date/address/city/postcode that
        // were previously saved (e.g. via CompleteProfile), or birthday-reward eligibility
        // and address data are silently lost.
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var service = CreateService(db);
        var birthDate = new DateTime(1990, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var registered = await service.RegisterAsync(company.Id,
            new RegisterMemberRequest("6900000017", "000000", "A", "B", "a@b.com",
                birthDate, "Str 1", "Athens", "11111", null, "App"));

        // Simulate the comms-preferences screen: only name/email/consent are sent.
        await service.UpdateAsync(company.Id, registered.Id,
            new UpdateMemberRequest("A", "B", "a@b.com", null, null, null, null,
                ConsentSms: true, ConsentEmail: false, ConsentViber: false));

        var member = await db.Members.FindAsync(registered.Id);
        Assert.Equal(birthDate, member!.BirthDate);
        Assert.Equal("Str 1", member.Address);
        Assert.Equal("Athens", member.City);
        Assert.Equal("11111", member.PostCode);
    }

    [Fact]
    public async Task GetByCompanyAsync_ReturnsOnlyMembersOfThatCompany()
    {
        await using var db = CreateContext();
        var company1 = await AddCompanyAsync(db, "A");
        var company2 = await AddCompanyAsync(db, "B");
        var service = CreateService(db);
        await service.RegisterAsync(company1.Id,
            new RegisterMemberRequest("6900000008", "000000", "A", "B", null, null, null, null, null, null, "App", false, false, false));
        await service.RegisterAsync(company2.Id,
            new RegisterMemberRequest("6900000009", "000000", "A", "B", null, null, null, null, null, null, "App", false, false, false));

        var result = await service.GetByCompanyAsync(company1.Id);

        Assert.Single(result.Items);
        Assert.Equal(1, result.TotalCount);
        Assert.Equal("6900000008", result.Items.Single().MobileNumber);
    }

    [Fact]
    public async Task GetByCompanyAsync_PagesResults_WithStableOrderingAndTotalCount()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        for (var i = 0; i < 5; i++)
        {
            db.Members.Add(new Member
            {
                CompanyId = company.Id,
                MobileNumber = $"690000001{i}",
                RegDate = new DateTime(2024, 1, 1 + i, 0, 0, 0, DateTimeKind.Utc)
            });
        }
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var page1 = await service.GetByCompanyAsync(company.Id, page: 1, pageSize: 2);
        var page2 = await service.GetByCompanyAsync(company.Id, page: 2, pageSize: 2);

        Assert.Equal(5, page1.TotalCount);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal("6900000014", page1.Items[0].MobileNumber); // newest RegDate first
        Assert.Equal("6900000013", page1.Items[1].MobileNumber);
        Assert.Equal("6900000012", page2.Items[0].MobileNumber);
        Assert.Equal("6900000011", page2.Items[1].MobileNumber);
        Assert.True(page1.HasMore);
    }

    [Fact]
    public async Task GetByCompanyAsync_FiltersBySearch_NameAndMobile()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6911111111", FirstName = "Maria", LastName = "Papadopoulou" });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6922222222", FirstName = "Nikos", LastName = "Ioannou" });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var byName = await service.GetByCompanyAsync(company.Id, search: "maria");
        var byMobile = await service.GetByCompanyAsync(company.Id, search: "692222");

        Assert.Single(byName.Items);
        Assert.Equal("6911111111", byName.Items[0].MobileNumber);
        Assert.Single(byMobile.Items);
        Assert.Equal("6922222222", byMobile.Items[0].MobileNumber);
    }

    [Fact]
    public async Task GetByCompanyAsync_FiltersByStatusAndSource()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var store = new Store { CompanyId = company.Id, BusinessName = "S1", VatNumber = "V1", ZipCode = "11111", Address = "a", City = "c", Region = "r", Phone = "p", Email = "s@x" };
        db.Stores.Add(store);
        await db.SaveChangesAsync();
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000021", IsActive = true, RegStoreId = store.Id });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000022", IsActive = false });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var active = await service.GetByCompanyAsync(company.Id, status: "active");
        var inactive = await service.GetByCompanyAsync(company.Id, status: "inactive");
        var viaStore = await service.GetByCompanyAsync(company.Id, source: "store");
        var selfReg = await service.GetByCompanyAsync(company.Id, source: "self");

        Assert.Equal("6900000021", Assert.Single(active.Items).MobileNumber);
        Assert.Equal("6900000022", Assert.Single(inactive.Items).MobileNumber);
        Assert.Equal("6900000021", Assert.Single(viaStore.Items).MobileNumber);
        Assert.Equal("6900000022", Assert.Single(selfReg.Items).MobileNumber);
    }

    [Fact]
    public async Task GetByCompanyAsync_FiltersByRegistrationStore()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var s1 = new Store { CompanyId = company.Id, BusinessName = "S1", VatNumber = "V1", ZipCode = "11111", Address = "a", City = "c", Region = "r", Phone = "p", Email = "s1@x" };
        var s2 = new Store { CompanyId = company.Id, BusinessName = "S2", VatNumber = "V2", ZipCode = "11111", Address = "a", City = "c", Region = "r", Phone = "p", Email = "s2@x" };
        db.Stores.AddRange(s1, s2);
        await db.SaveChangesAsync();
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000041", RegStoreId = s1.Id });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000042", RegStoreId = s2.Id });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000043" });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var atS1 = await service.GetByCompanyAsync(company.Id, storeId: s1.Id);
        var unfiltered = await service.GetByCompanyAsync(company.Id, storeId: null);

        Assert.Equal("6900000041", Assert.Single(atS1.Items).MobileNumber);
        Assert.Equal(3, unfiltered.TotalCount);
    }

    [Fact]
    public async Task GetByCompanyAsync_FiltersByPurchaseStore()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var s1 = new Store { CompanyId = company.Id, BusinessName = "S1", VatNumber = "V1", ZipCode = "11111", Address = "a", City = "c", Region = "r", Phone = "p", Email = "s1@x" };
        var s2 = new Store { CompanyId = company.Id, BusinessName = "S2", VatNumber = "V2", ZipCode = "11111", Address = "a", City = "c", Region = "r", Phone = "p", Email = "s2@x" };
        db.Stores.AddRange(s1, s2);
        await db.SaveChangesAsync();
        // Registered at S2 but bought at S1 — must match the purchase filter for S1, not S2.
        var buyer = new Member { CompanyId = company.Id, MobileNumber = "6900000051", RegStoreId = s2.Id };
        var other = new Member { CompanyId = company.Id, MobileNumber = "6900000052", RegStoreId = s1.Id };
        db.Members.AddRange(buyer, other);
        await db.SaveChangesAsync();
        db.Receipts.Add(new Receipt { Id = "R1", MemberId = buyer.Id, StoreId = s1.Id, TaxMachineSerial = "X1", ReceiptDateTime = DateTime.UtcNow });
        db.Receipts.Add(new Receipt { Id = "R2", MemberId = buyer.Id, StoreId = s1.Id, TaxMachineSerial = "X1", ReceiptDateTime = DateTime.UtcNow });
        db.Receipts.Add(new Receipt { Id = "R3", MemberId = other.Id, StoreId = s2.Id, TaxMachineSerial = "X2", ReceiptDateTime = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var atS1 = await service.GetByCompanyAsync(company.Id, purchasedStoreId: s1.Id);
        var regS2BoughtS1 = await service.GetByCompanyAsync(company.Id, storeId: s2.Id, purchasedStoreId: s1.Id);
        var regS1BoughtS1 = await service.GetByCompanyAsync(company.Id, storeId: s1.Id, purchasedStoreId: s1.Id);

        Assert.Equal(1, atS1.TotalCount); // no duplicates despite two receipts
        Assert.Equal("6900000051", Assert.Single(atS1.Items).MobileNumber);
        Assert.Equal("6900000051", Assert.Single(regS2BoughtS1.Items).MobileNumber);
        Assert.Empty(regS1BoughtS1.Items);
    }

    [Fact]
    public async Task GetByCompanyAsync_FiltersByCategory_IncludingNone()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var gold = new MemberCategory { CompanyId = company.Id, Name = "Gold" };
        db.MemberCategories.Add(gold);
        await db.SaveChangesAsync();
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000031", CategoryId = gold.Id });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000032" });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var goldOnly = await service.GetByCompanyAsync(company.Id, category: "gold");
        var noTier = await service.GetByCompanyAsync(company.Id, category: "none");
        var all = await service.GetByCompanyAsync(company.Id, category: "all");

        Assert.Equal("6900000031", Assert.Single(goldOnly.Items).MobileNumber);
        Assert.Equal("6900000032", Assert.Single(noTier.Items).MobileNumber);
        Assert.Equal(2, all.TotalCount);
    }

    [Fact]
    public async Task GetByCompanyAsync_SortsByPoints_HighestFirst()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000061", TotalUsablePoints = 50 });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000062", TotalUsablePoints = 900 });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000063", TotalUsablePoints = 300 });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var result = await service.GetByCompanyAsync(company.Id, sort: "points");

        Assert.Equal(["6900000062", "6900000063", "6900000061"], result.Items.Select(m => m.MobileNumber));
    }

    [Fact]
    public async Task GetByCompanyAsync_SortsByName_UnnamedMembersLast()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000071" });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000072", FirstName = "Nikos", LastName = "Ioannou" });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000073", FirstName = "Anna", LastName = "Zervou" });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var result = await service.GetByCompanyAsync(company.Id, sort: "name");

        Assert.Equal(["6900000073", "6900000072", "6900000071"], result.Items.Select(m => m.MobileNumber));
    }

    [Fact]
    public async Task GetByCompanyAsync_UnknownSort_FallsBackToNewestFirst()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000081", RegDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = "6900000082", RegDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var result = await service.GetByCompanyAsync(company.Id, sort: "Id; DROP TABLE members");

        Assert.Equal(["6900000082", "6900000081"], result.Items.Select(m => m.MobileNumber));
    }

    [Fact]
    public async Task UpdateCardAddressAsync_UpdatesCardAndAddress_LeavesECard()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var member = await AddCardMemberAsync(db, company.Id, "6900000101", "OLD-1");
        var service = CreateService(db);

        await service.UpdateCardAddressAsync(company.Id, member.Id, new UpdateMemberCardAddressRequest(
            "  NEW-1  ", "  Ermou 10  ", "  Patra  ", "  26221  "));

        var saved = await db.Members.SingleAsync();
        Assert.Equal("NEW-1", saved.PhysicalCardNumber);
        Assert.Equal("EC-KEEP", saved.ECardNumber);
        Assert.Equal("Ermou 10", saved.Address);
        Assert.Equal("Patra", saved.City);
        Assert.Equal("26221", saved.PostCode);
        Assert.Equal("Ada", saved.FirstName);
    }

    [Fact]
    public async Task UpdateCardAddressAsync_NullFields_LeaveExistingValues()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var member = await AddCardMemberAsync(db, company.Id, "6900000102", "KEEP-1");
        var service = CreateService(db);

        await service.UpdateCardAddressAsync(company.Id, member.Id,
            new UpdateMemberCardAddressRequest(null, null, null, null));

        var saved = await db.Members.SingleAsync();
        Assert.Equal("KEEP-1", saved.PhysicalCardNumber);
        Assert.Equal("EC-KEEP", saved.ECardNumber);
        Assert.Equal("Old street", saved.Address);
        Assert.Equal("Athens", saved.City);
        Assert.Equal("10431", saved.PostCode);
    }

    [Fact]
    public async Task UpdateCardAddressAsync_EmptyString_ClearsFields()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var member = await AddCardMemberAsync(db, company.Id, "6900000103", "CLEAR-1");
        var service = CreateService(db);

        await service.UpdateCardAddressAsync(company.Id, member.Id,
            new UpdateMemberCardAddressRequest("  ", "", " ", ""));

        var saved = await db.Members.SingleAsync();
        Assert.Null(saved.PhysicalCardNumber);
        Assert.Equal("EC-KEEP", saved.ECardNumber);
        Assert.Null(saved.Address);
        Assert.Null(saved.City);
        Assert.Null(saved.PostCode);
    }

    [Fact]
    public async Task UpdateCardAddressAsync_DuplicateCardInCompany_ThrowsAndDoesNotSave()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        await AddCardMemberAsync(db, company.Id, "6900000104", "TAKEN");
        var member = await AddCardMemberAsync(db, company.Id, "6900000105", "MINE");
        var service = CreateService(db);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateCardAddressAsync(company.Id, member.Id,
                new UpdateMemberCardAddressRequest(" TAKEN ", "New street", "Volos", "38221")));

        Assert.Equal("CardNumberInUse", ex.Message);
        var saved = await db.Members.SingleAsync(m => m.Id == member.Id);
        Assert.Equal("MINE", saved.PhysicalCardNumber);
        Assert.Equal("Old street", saved.Address);
    }

    [Fact]
    public async Task UpdateCardAddressAsync_SameCard_AndSameCardInOtherCompany_Succeed()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var other = await AddCompanyAsync(db, "2");
        var member = await AddCardMemberAsync(db, company.Id, "6900000106", "OWN");
        await AddCardMemberAsync(db, other.Id, "6900000107", "OTHER-CO");
        var service = CreateService(db);

        await service.UpdateCardAddressAsync(company.Id, member.Id,
            new UpdateMemberCardAddressRequest("OWN", null, null, null));
        await service.UpdateCardAddressAsync(company.Id, member.Id,
            new UpdateMemberCardAddressRequest("OTHER-CO", null, null, null));

        var saved = await db.Members.SingleAsync(m => m.Id == member.Id);
        Assert.Equal("OTHER-CO", saved.PhysicalCardNumber);
    }

    [Fact]
    public async Task UpdateCardAddressAsync_WrongCompany_ThrowsAndDoesNotChange()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var other = await AddCompanyAsync(db, "2");
        var member = await AddCardMemberAsync(db, company.Id, "6900000108", "STAY");
        var service = CreateService(db);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.UpdateCardAddressAsync(other.Id, member.Id,
                new UpdateMemberCardAddressRequest("NEW", "New", "New", "11111")));

        var saved = await db.Members.SingleAsync();
        Assert.Equal("STAY", saved.PhysicalCardNumber);
        Assert.Equal("Old street", saved.Address);
        Assert.Equal(company.Id, saved.CompanyId);
    }

    [Fact]
    public async Task UpdateCardAddressAsync_InvalidPostCode_ThrowsAndDoesNotSave()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var member = await AddCardMemberAsync(db, company.Id, "6900000109", "CARD");
        var service = CreateService(db);

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UpdateCardAddressAsync(company.Id, member.Id,
                new UpdateMemberCardAddressRequest("NEW-CARD", "New street", "Volos", "2622")));

        Assert.Equal("InvalidPostCode", ex.Message);
        var saved = await db.Members.SingleAsync();
        Assert.Equal("CARD", saved.PhysicalCardNumber);
        Assert.Equal("Old street", saved.Address);
        Assert.Equal("10431", saved.PostCode);
    }

    private static async Task<Member> AddCardMemberAsync(
        AppDbContext db, int companyId, string mobile, string? card)
    {
        var member = new Member
        {
            CompanyId = companyId,
            MobileNumber = mobile,
            FirstName = "Ada",
            PhysicalCardNumber = card,
            ECardNumber = "EC-KEEP",
            Address = "Old street",
            City = "Athens",
            PostCode = "10431"
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public Task SendAsync(string to, string subject, string htmlBody) => Task.CompletedTask;

        public Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BulkEmailResult>>(messages.Select(m => new BulkEmailResult(m.To, true, null)).ToList());
    }
}
