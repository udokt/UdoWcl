using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Options;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class AuthServiceTests
{
    private const int CompanyId = 1;
    private const string Mobile = "6912345678";

    // ExecuteUpdateAsync (used by AuthService.RefreshMemberTokenAsync) is not supported by the
    // EF Core InMemory provider, so these tests use a real SQLite in-memory database instead.
    // The connection must stay open for the lifetime of the context or the database is dropped.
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

    /// <summary>
    /// Owns the underlying SQLite connection so it is disposed together with the context, and
    /// re-maps Member.Version away from Postgres's xmin system column (SQLite has no equivalent)
    /// to a plain client-generated concurrency token so inserts/updates work under test.
    /// </summary>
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

    private static IConfiguration CreateConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "unit-test-super-secret-signing-key-0123456789",
                ["Jwt:Issuer"] = "UdoWcl.Tests",
                ["Jwt:Audience"] = "UdoWcl.Tests"
            })
            .Build();

    private static (UserManager<AppUser> userManager, SignInManager<AppUser> signInManager) CreateIdentityManagers(AppDbContext db)
    {
        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddHttpContextAccessor();
        services.AddLogging();
        services.AddIdentity<AppUser, IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<UserManager<AppUser>>(), provider.GetRequiredService<SignInManager<AppUser>>());
    }

    private static AuthService CreateSut(AppDbContext db, FakeSmsSender sms, ReviewerOptions? reviewerOptions = null,
        OtpSecurityOptions? otpSecurityOptions = null)
    {
        var (userManager, signInManager) = CreateIdentityManagers(db);
        var reviewer = Options.Create(reviewerOptions ?? new ReviewerOptions());
        return new AuthService(db, userManager, signInManager, CreateConfiguration(), reviewer, sms,
            Options.Create(otpSecurityOptions ?? Enforced()), NullLogger<AuthService>.Instance);
    }

    private static OtpSecurityOptions Enforced() => new() { Mode = OtpSecurityOptions.EnforceMode };

    private static async Task<Member> CreateMemberAsync(AppDbContext db)
    {
        if (!await db.Companies.AnyAsync(c => c.Id == CompanyId))
        {
            db.Companies.Add(new Company
            {
                Id = CompanyId,
                Name = "Test Co",
                VatNumber = "123456789",
                Email = "test@example.com",
                Phone = "2101234567"
            });
            await db.SaveChangesAsync();
        }

        var member = new Member
        {
            CompanyId = CompanyId,
            MobileNumber = Mobile,
            FirstName = "Test",
            LastName = "Member",
            IsActive = true
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    [Fact]
    public async Task SendOtpAsync_PersistsOtp_AndSendsSms()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);

        await sut.SendOtpAsync(Mobile, "MemberLogin");

        Assert.Single(sms.Sent);
        var otp = await db.OtpRequests.SingleAsync(o => o.MobileNumber == Mobile);
        Assert.Equal("MemberLogin", otp.Purpose);
        Assert.False(otp.IsUsed);
        Assert.True(otp.ExpiresAt > DateTime.UtcNow);
    }

    [Fact]
    public async Task SendOtpAsync_ThrowsRateLimited_OnFourthRequestWithinWindow()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);

        await sut.SendOtpAsync(Mobile, "MemberLogin");
        await sut.SendOtpAsync(Mobile, "MemberLogin");
        await sut.SendOtpAsync(Mobile, "MemberLogin");

        await Assert.ThrowsAsync<OtpRateLimitedException>(() => sut.SendOtpAsync(Mobile, "MemberLogin"));
    }

    [Fact]
    public async Task SendOtpAsync_DoesNotPersistOrCountTowardRateLimit_WhenDeliveryFails()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender(succeed: false);
        var sut = CreateSut(db, sms);

        await Assert.ThrowsAsync<OtpDeliveryFailedException>(() => sut.SendOtpAsync(Mobile, "MemberLogin"));

        Assert.Empty(await db.OtpRequests.ToListAsync());
    }

    [Fact]
    public async Task MemberLoginAsync_Fails_WhenOtpInvalid()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var sut = CreateSut(db, new FakeSmsSender());

        var (data, error) = await sut.MemberLoginAsync(CompanyId, Mobile, "000000");

        Assert.Null(data);
        Assert.Equal("InvalidOrExpiredOtp", error);
    }

    [Fact]
    public async Task MemberLoginAsync_IssuesTokens_AndConsumesOtp_WhenValid()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        await CreateMemberAsync(db);

        await sut.SendOtpAsync(Mobile, "MemberLogin");
        var otpCode = sms.Sent[0].Message[^6..];

        var (data, error) = await sut.MemberLoginAsync(CompanyId, Mobile, otpCode);

        Assert.Null(error);
        Assert.NotNull(data);
        Assert.False(string.IsNullOrWhiteSpace(data!.Token));
        Assert.False(string.IsNullOrWhiteSpace(data.RefreshToken));

        var otp = await db.OtpRequests.AsNoTracking().SingleAsync(o => o.MobileNumber == Mobile);
        Assert.True(otp.IsUsed);

        // Replaying the same OTP must fail — single use only.
        var (secondData, secondError) = await sut.MemberLoginAsync(CompanyId, Mobile, otpCode);
        Assert.Null(secondData);
        Assert.Equal("InvalidOrExpiredOtp", secondError);
    }

    [Fact]
    public async Task RefreshMemberTokenAsync_ReturnsNewTokens_AndRotatesRefreshToken()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        var member = await CreateMemberAsync(db);

        var issued = await sut.IssueMemberTokensAsync(member.Id);
        Assert.NotNull(issued);

        var refreshed = await sut.RefreshMemberTokenAsync(issued!.RefreshToken!);

        Assert.NotNull(refreshed);
        Assert.NotEqual(issued.RefreshToken, refreshed!.RefreshToken);
        Assert.NotEqual(issued.Token, refreshed.Token);

        // Original refresh token must now be revoked and unusable (rotation).
        var reuse = await sut.RefreshMemberTokenAsync(issued.RefreshToken!);
        Assert.Null(reuse);
    }

    [Fact]
    public async Task RefreshMemberTokenAsync_ReuseOfRevokedToken_RevokesAllActiveTokensForMember()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        var member = await CreateMemberAsync(db);

        var issued = await sut.IssueMemberTokensAsync(member.Id);
        var rotated = await sut.RefreshMemberTokenAsync(issued!.RefreshToken!);
        Assert.NotNull(rotated);

        // Replay the already-rotated (revoked) original token -> breach detection.
        var reuse = await sut.RefreshMemberTokenAsync(issued.RefreshToken!);
        Assert.Null(reuse);

        // The newly rotated token should also now be revoked as a defensive measure.
        var secondUse = await sut.RefreshMemberTokenAsync(rotated!.RefreshToken!);
        Assert.Null(secondUse);
    }

    [Fact]
    public async Task LogoutMemberAsync_RevokesOnlyTheCapturedRefreshToken()
    {
        await using var db = CreateContext();
        var sut = CreateSut(db, new FakeSmsSender());
        var member = await CreateMemberAsync(db);

        var loggedOutSession = await sut.IssueMemberTokensAsync(member.Id);
        var newerSession = await sut.IssueMemberTokensAsync(member.Id);
        Assert.NotNull(loggedOutSession);
        Assert.NotNull(newerSession);

        await sut.LogoutMemberAsync(member.Id, loggedOutSession!.RefreshToken);

        // Do not refresh the captured token here: reuse of an already-revoked token is
        // theft detection and would revoke the newer session, hiding the assertion.
        var active = await db.MemberRefreshTokens
            .AsNoTracking()
            .Where(t => t.MemberId == member.Id && t.RevokedAt == null)
            .ToListAsync();
        Assert.Single(active);
        Assert.NotNull(await sut.RefreshMemberTokenAsync(newerSession!.RefreshToken!));
    }

    [Fact]
    public async Task RefreshMemberTokenAsync_ReturnsNull_ForUnknownToken()
    {
        await using var db = CreateContext();
        var sut = CreateSut(db, new FakeSmsSender());

        var result = await sut.RefreshMemberTokenAsync("not-a-real-token");

        Assert.Null(result);
    }

    // ── Reviewer bypass (H-04) ──────────────────────────────────────────────
    private static ReviewerOptions ReviewerConfig() =>
        new() { Mobile = "6900000000", Otp = "123456", CompanyId = CompanyId };

    [Fact]
    public async Task SendOtpAsync_SkipsSmsAndPersistence_ForReviewerNumber_OnLogin()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms, ReviewerConfig());

        await sut.SendOtpAsync("6900000000", "MemberLogin");

        Assert.Empty(sms.Sent);
        Assert.Empty(await db.OtpRequests.ToListAsync());
    }

    [Fact]
    public async Task SendOtpAsync_SkipsSmsAndPersistence_ForReviewerNumber_OnRedemptionConfirm()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms, ReviewerConfig());

        await sut.SendOtpAsync("6900000000", "RedemptionConfirm");

        Assert.Empty(sms.Sent);
        Assert.Empty(await db.OtpRequests.ToListAsync());
    }

    [Fact]
    public async Task VerifyOtpAsync_AcceptsFixedCode_ForReviewer_OnRedemptionConfirm()
    {
        await using var db = CreateContext();
        var sut = CreateSut(db, new FakeSmsSender(), ReviewerConfig());

        var (valid, error) = await sut.VerifyOtpAsync("6900000000", "123456", "RedemptionConfirm");

        Assert.True(valid);
        Assert.Null(error);
    }

    [Fact]
    public async Task VerifyOtpAsync_RejectsWrongCode_ForReviewerNumber()
    {
        await using var db = CreateContext();
        var sut = CreateSut(db, new FakeSmsSender(), ReviewerConfig());

        var (valid, error) = await sut.VerifyOtpAsync("6900000000", "000000", "RedemptionConfirm");

        Assert.False(valid);
        Assert.Equal("InvalidOrExpiredOtp", error);
    }

    [Fact]
    public async Task SendOtpAsync_SendsRealSms_ForNonReviewerNumber_EvenWhenReviewerConfigured()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms, ReviewerConfig());

        await sut.SendOtpAsync(Mobile, "MemberLogin");

        Assert.Single(sms.Sent);
        Assert.Single(await db.OtpRequests.ToListAsync());
    }

    [Fact]
    public async Task VerifyOtpAsync_DoesNotBypass_WhenReviewerNotConfigured()
    {
        await using var db = CreateContext();
        var sut = CreateSut(db, new FakeSmsSender());

        var (valid, _) = await sut.VerifyOtpAsync("6900000000", "123456", "RedemptionConfirm");

        Assert.False(valid);
    }

    // ── OTP brute-force protection (H1) ────────────────────────────────────────────────────────────────────

    private static string WrongCode(string actual) => actual == "000000" ? "111111" : "000000";

    // MemberLogin and RedemptionConfirm SMS texts end with the 6-digit code.
    private static async Task<string> SendAndReadCodeAsync(AuthService sut, FakeSmsSender sms, string purpose = "MemberLogin")
    {
        await sut.SendOtpAsync(Mobile, purpose);
        return sms.Sent[^1].Message[^6..];
    }

    private static async Task BurnCodesAsync(AuthService sut, FakeSmsSender sms, int codes)
    {
        for (var c = 0; c < codes; c++)
        {
            var code = await SendAndReadCodeAsync(sut, sms);
            for (var i = 0; i < 5; i++)
                await sut.VerifyOtpAsync(Mobile, WrongCode(code), "MemberLogin");
        }
    }

    [Fact]
    public async Task SendOtpAsync_GeneratesSixDigitCode()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);

        var code = await SendAndReadCodeAsync(sut, sms);

        Assert.Matches("^[0-9]{6}$", code);
        Assert.Equal(code, (await db.OtpRequests.SingleAsync()).OtpCode);
    }

    [Fact]
    public async Task WrongGuesses_InvalidateCode_AtLimit_EvenForTheCorrectCode()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        var code = await SendAndReadCodeAsync(sut, sms);

        for (var i = 0; i < 5; i++)
            Assert.Equal("InvalidOrExpiredOtp", (await sut.VerifyOtpAsync(Mobile, WrongCode(code), "MemberLogin")).error);

        var (data, error) = await sut.MemberLoginAsync(CompanyId, Mobile, code);

        Assert.Null(data);
        Assert.Equal("InvalidOrExpiredOtp", error);
        var otp = await db.OtpRequests.AsNoTracking().SingleAsync();
        Assert.True(otp.IsUsed);
        Assert.Equal(5, otp.FailedAttempts);
        Assert.NotNull(otp.LastFailedAt);
    }

    [Fact]
    public async Task CorrectCode_AfterTypos_WorksThroughVerifyThenLogin_WithoutCountingAsFailure()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        var code = await SendAndReadCodeAsync(sut, sms);

        for (var i = 0; i < 4; i++)
            await sut.VerifyOtpAsync(Mobile, WrongCode(code), "MemberLogin");

        // The published app calls otp/verify and then member/login with the same code.
        var (valid, verifyError) = await sut.VerifyOtpAsync(Mobile, code, "MemberLogin");
        var (data, loginError) = await sut.MemberLoginAsync(CompanyId, Mobile, code);

        Assert.True(valid);
        Assert.Null(verifyError);
        Assert.Null(loginError);
        Assert.NotNull(data);
        var otp = await db.OtpRequests.AsNoTracking().SingleAsync();
        Assert.True(otp.IsUsed);
        Assert.Equal(4, otp.FailedAttempts);
    }

    [Fact]
    public async Task WrongGuesses_OnLogin_AreCountedToo()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        var code = await SendAndReadCodeAsync(sut, sms);

        for (var i = 0; i < 5; i++)
            await sut.MemberLoginAsync(CompanyId, Mobile, WrongCode(code));

        var (data, error) = await sut.MemberLoginAsync(CompanyId, Mobile, code);

        Assert.Null(data);
        Assert.Equal("InvalidOrExpiredOtp", error);
    }

    [Fact]
    public async Task LogOnlyMode_CountsButNeverInvalidatesOrLocks()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms, otpSecurityOptions: new OtpSecurityOptions { Mode = "LogOnly" });
        var code = await SendAndReadCodeAsync(sut, sms);

        for (var i = 0; i < 16; i++)
            await sut.VerifyOtpAsync(Mobile, WrongCode(code), "MemberLogin");

        var (data, error) = await sut.MemberLoginAsync(CompanyId, Mobile, code);

        Assert.Null(error);
        Assert.NotNull(data);
        Assert.Equal(16, (await db.OtpRequests.AsNoTracking().SingleAsync()).FailedAttempts);
    }

    [Fact]
    public async Task Lockout_AfterTooManyWrongGuesses_BlocksChecksAndSends()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);

        await BurnCodesAsync(sut, sms, codes: 3);

        Assert.Equal("TooManyRequests", (await sut.VerifyOtpAsync(Mobile, "123456", "MemberLogin")).error);
        Assert.Equal("TooManyRequests", (await sut.MemberLoginAsync(CompanyId, Mobile, "123456")).error);
        Assert.Equal("TooManyRequests", (await sut.ConsumeOtpAsync(Mobile, "123456", "MemberRegister")).error);
        await Assert.ThrowsAsync<OtpRateLimitedException>(() => sut.SendOtpAsync(Mobile, "RedemptionConfirm"));
        Assert.Equal(3, sms.Sent.Count);
    }

    [Fact]
    public async Task Lockout_DoesNotAffectOtherMobiles()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        await BurnCodesAsync(sut, sms, codes: 3);

        await sut.SendOtpAsync("6987654321", "MemberLogin");
        var code = sms.Sent[^1].Message[^6..];

        Assert.True((await sut.ConsumeOtpAsync("6987654321", code, "MemberLogin")).valid);
    }

    [Fact]
    public async Task Lockout_Expires_AfterLockoutMinutes()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        await BurnCodesAsync(sut, sms, codes: 3);

        var sixteenMinutesAgo = DateTime.UtcNow.AddMinutes(-16);
        await db.OtpRequests.ExecuteUpdateAsync(s => s.SetProperty(o => o.LastFailedAt, (DateTime?)sixteenMinutesAgo));

        var code = await SendAndReadCodeAsync(sut, sms, "RedemptionConfirm");
        var (valid, error) = await sut.ConsumeOtpAsync(Mobile, code, "RedemptionConfirm");

        Assert.True(valid);
        Assert.Null(error);
    }

    [Fact]
    public async Task Resending_BeforeTheCodeBurns_DoesNotAvoidTheLockout()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);

        // 4 wrong guesses per code never burns a code, but the guesses still add up per mobile.
        foreach (var purpose in new[] { "MemberLogin", "MemberLogin", "MemberLogin", "RedemptionConfirm" })
        {
            var code = await SendAndReadCodeAsync(sut, sms, purpose);
            for (var i = 0; i < 4; i++)
                await sut.VerifyOtpAsync(Mobile, WrongCode(code), purpose);
        }

        Assert.Equal("TooManyRequests", (await sut.VerifyOtpAsync(Mobile, "123456", "RedemptionConfirm")).error);
    }

    [Fact]
    public async Task DailySendCap_BlocksFurtherSms_WhenEnforced()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms);
        for (var i = 0; i < 6; i++)
            db.OtpRequests.Add(new OtpRequest
            {
                MobileNumber = Mobile, OtpCode = "123456", Purpose = "MemberLogin", IsUsed = true,
                CreatedAt = DateTime.UtcNow.AddHours(-2), ExpiresAt = DateTime.UtcNow.AddHours(-2).AddMinutes(5)
            });
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<OtpRateLimitedException>(() => sut.SendOtpAsync(Mobile, "MemberLogin"));
        Assert.Empty(sms.Sent);
    }

    [Fact]
    public async Task DailySendCap_OnlyLogs_InLogOnlyMode()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var sut = CreateSut(db, sms, otpSecurityOptions: new OtpSecurityOptions { Mode = "LogOnly" });
        for (var i = 0; i < 6; i++)
            db.OtpRequests.Add(new OtpRequest
            {
                MobileNumber = Mobile, OtpCode = "123456", Purpose = "MemberLogin", IsUsed = true,
                CreatedAt = DateTime.UtcNow.AddHours(-2), ExpiresAt = DateTime.UtcNow.AddHours(-2).AddMinutes(5)
            });
        await db.SaveChangesAsync();

        await sut.SendOtpAsync(Mobile, "MemberLogin");

        Assert.Single(sms.Sent);
    }

    [Fact]
    public async Task ReviewerOtp_IsLockedOut_AfterWrongCodes()
    {
        // Own reviewer number: the reviewer limiter is process-wide state keyed by mobile.
        const string reviewerMobile = "6900000001";
        await using var db = CreateContext();
        var sut = CreateSut(db, new FakeSmsSender(),
            new ReviewerOptions { Mobile = reviewerMobile, Otp = "123456", CompanyId = CompanyId });

        for (var i = 0; i < 5; i++)
            Assert.Equal("InvalidOrExpiredOtp", (await sut.VerifyOtpAsync(reviewerMobile, "000000", "MemberLogin")).error);

        var (valid, error) = await sut.ConsumeOtpAsync(reviewerMobile, "123456", "MemberLogin");

        Assert.False(valid);
        Assert.Equal("TooManyRequests", error);
    }

    // -- Staff (operator / cashier) deletion -------------------------------------------------

    private const string StaffEmail = "cashier@example.com";
    private const string StaffPassword = "Cashier123";

    private static async Task<(AuthService sut, UserManager<AppUser> userManager, AppUser user)> CreateStaffAsync(
        AppDbContext db, string userType = "CashierPos")
    {
        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddHttpContextAccessor();
        services.AddLogging();
        // Same password policy as UdoWcl.ApiService/Program.cs.
        services.AddIdentity<AppUser, IdentityRole>(options =>
            {
                options.Password.RequireDigit           = true;
                options.Password.RequiredLength         = 8;
                options.Password.RequireNonAlphanumeric = false;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        var provider = services.BuildServiceProvider();

        var userManager = provider.GetRequiredService<UserManager<AppUser>>();
        var roleManager = provider.GetRequiredService<RoleManager<IdentityRole>>();
        await roleManager.CreateAsync(new IdentityRole(userType));

        var user = new AppUser
        {
            UserName = StaffEmail,
            Email = StaffEmail,
            FirstName = "Nikos",
            LastName = "Papadopoulos",
            UserType = userType,
            CompanyId = CompanyId,
            IsActive = true
        };
        Assert.True((await userManager.CreateAsync(user, StaffPassword)).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(user, userType)).Succeeded);

        var sut = new AuthService(db, userManager, provider.GetRequiredService<SignInManager<AppUser>>(),
            CreateConfiguration(), Options.Create(new ReviewerOptions()), new FakeSmsSender(),
            Options.Create(Enforced()), NullLogger<AuthService>.Instance);
        return (sut, userManager, user);
    }

    [Fact]
    public async Task DeleteStaffUserAsync_RemovesUserCompletely_WhenNothingReferencesIt()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var (sut, userManager, user) = await CreateStaffAsync(db);
        Assert.NotNull(await sut.OperatorLoginAsync(new OperatorLoginRequest(StaffEmail, StaffPassword)));

        var result = await sut.DeleteStaffUserAsync(user.Id);

        Assert.Equal(StaffDeleteResult.Deleted, result);
        db.ChangeTracker.Clear();
        Assert.Null(await userManager.FindByIdAsync(user.Id));
        Assert.False(await db.AppUserRefreshTokens.AnyAsync(t => t.AppUserId == user.Id));
    }

    [Fact]
    public async Task DeleteStaffUserAsync_AnonymisesAndKeepsLedger_WhenTransactionReferencesUser()
    {
        await using var db = CreateContext();
        var member = await CreateMemberAsync(db);
        var (sut, userManager, user) = await CreateStaffAsync(db);
        Assert.NotNull(await sut.OperatorLoginAsync(new OperatorLoginRequest(StaffEmail, StaffPassword)));

        db.MemberTransactions.Add(new MemberTransaction
        {
            MemberId = member.Id,
            TransactionKind = "ManualAdjustment",
            Points = 50,
            CreatedByUserId = user.Id
        });
        await db.SaveChangesAsync();

        var result = await sut.DeleteStaffUserAsync(user.Id);

        Assert.Equal(StaffDeleteResult.Anonymised, result);
        db.ChangeTracker.Clear();

        var kept = await userManager.FindByIdAsync(user.Id);
        Assert.NotNull(kept);
        Assert.NotNull(kept.DeletedAt);
        Assert.False(kept.IsActive);
        Assert.Null(kept.FirstName);
        Assert.Null(kept.LastName);
        Assert.Null(kept.PasswordHash);
        Assert.Equal($"deleted-{user.Id}@deleted.invalid", kept.Email);
        Assert.Empty(await userManager.GetRolesAsync(kept));

        // The ledger row still points at the (now anonymised) account.
        Assert.Equal(user.Id, (await db.MemberTransactions.SingleAsync()).CreatedByUserId);

        // Sessions are revoked and the old credentials no longer work.
        Assert.False(await db.AppUserRefreshTokens.AnyAsync(t => t.AppUserId == user.Id && t.RevokedAt == null));
        Assert.Null(await sut.OperatorLoginAsync(new OperatorLoginRequest(StaffEmail, StaffPassword)));
        Assert.Null(await userManager.FindByEmailAsync(StaffEmail));

        // A second delete is a no-op.
        Assert.Equal(StaffDeleteResult.NotFound, await sut.DeleteStaffUserAsync(user.Id));
    }

    [Fact]
    public async Task DeleteStaffUserAsync_RefusesPlatformAdmin()
    {
        await using var db = CreateContext();
        await CreateMemberAsync(db);
        var (sut, userManager, user) = await CreateStaffAsync(db, "PlatformAdmin");

        var result = await sut.DeleteStaffUserAsync(user.Id);

        Assert.Equal(StaffDeleteResult.NotAllowed, result);
        db.ChangeTracker.Clear();
        Assert.NotNull(await userManager.FindByIdAsync(user.Id));
    }
}
