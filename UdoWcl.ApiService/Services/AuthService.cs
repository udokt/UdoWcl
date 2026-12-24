using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Options;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class AuthService(
    AppDbContext db,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    IConfiguration configuration,
    IOptions<ReviewerOptions> reviewerOptions,
    ISmsSender smsSender,
    IOptions<OtpSecurityOptions> otpSecurityOptions,
    ILogger<AuthService> logger) : IAuthService
{
    private const string InvalidOrExpiredOtp = "InvalidOrExpiredOtp";
    private const string TooManyRequests     = "TooManyRequests";

    // The reviewer code is fixed and never expires, so wrong guesses are counted in memory
    // (there is no OtpRequests row). Keyed by reviewer mobile; always enforced regardless of
    // OtpSecurity:Mode because a reviewer only ever types the one code they were given.
    private static readonly ConcurrentDictionary<string, ReviewerAttempts> ReviewerFailures = new();

    private sealed class ReviewerAttempts
    {
        public int Failures;
        public DateTime WindowStart;
        public DateTime LockedUntil;
    }

    // Purposes the reviewer's fixed OTP is allowed to satisfy. MemberLogin lets the reviewer
    // sign in; RedemptionConfirm lets them complete an OTP-gated coupon redemption (RewardKind
    // == "Coupon" && MemberCategoryId != null) — otherwise a reviewer testing "redeem reward"
    // would hit a second OTP wall they can never pass (no real SMS), a common store-review reject.
    private static readonly string[] ReviewerBypassPurposes = ["MemberLogin", "RedemptionConfirm"];

    // True for any OTP send/consume targeting the configured reviewer number on a bypassed
    // purpose, regardless of the code — used to skip the real SMS send in SendOtpAsync so the
    // reviewer never depends on receiving an actual message, and to route code checks to the
    // in-memory reviewer limiter (no OtpRequests row ever exists for this number/purpose).
    private bool IsReviewerBypassSend(string mobileNumber, string purpose)
    {
        var reviewer = reviewerOptions.Value;
        return reviewer.IsEnabled
            && Array.IndexOf(ReviewerBypassPurposes, purpose) >= 0
            && string.Equals(mobileNumber, reviewer.Mobile, StringComparison.Ordinal);
    }

    private (bool valid, string? error) CheckReviewerOtp(string mobileNumber, string otpCode)
    {
        var opts  = otpSecurityOptions.Value;
        var now   = DateTime.UtcNow;
        var state = ReviewerFailures.GetOrAdd(mobileNumber, _ => new ReviewerAttempts());
        lock (state)
        {
            if (now < state.LockedUntil)
                return (false, TooManyRequests);

            // Exact match (no normalization) — callers already use normalized Greek mobile format.
            if (string.Equals(otpCode, reviewerOptions.Value.Otp, StringComparison.Ordinal))
                return (true, null);

            if (now - state.WindowStart > TimeSpan.FromMinutes(opts.LockoutWindowMinutes))
            {
                state.WindowStart = now;
                state.Failures    = 0;
            }

            if (++state.Failures >= opts.MaxAttemptsPerCode)
            {
                state.LockedUntil = now.AddMinutes(opts.LockoutMinutes);
                state.Failures    = 0;
                logger.LogWarning("OTP lockout: reviewer number {Mobile} locked for {Minutes} min after {Attempts} wrong codes",
                    MaskMobile(mobileNumber), opts.LockoutMinutes, opts.MaxAttemptsPerCode);
            }
        }
        return (false, InvalidOrExpiredOtp);
    }

    internal static string MaskMobile(string? mobile) =>
        string.IsNullOrEmpty(mobile) || mobile.Length < 6
            ? "***"
            : mobile[..2] + new string('*', mobile.Length - 6) + mobile[^4..];

    /// <summary>
    /// True when this mobile made at least <c>LockoutFailedAttempts</c> wrong guesses (across all
    /// its codes and purposes) in the lockout window and the latest one is within <c>LockoutMinutes</c>.
    /// </summary>
    private async Task<bool> IsLockedOutAsync(string mobileNumber)
    {
        var opts        = otpSecurityOptions.Value;
        var now         = DateTime.UtcNow;
        var windowStart = now.AddMinutes(-opts.LockoutWindowMinutes);

        var failures = await db.OtpRequests
            .Where(o => o.MobileNumber == mobileNumber && o.LastFailedAt >= windowStart)
            .Select(o => new { o.FailedAttempts, o.LastFailedAt })
            .ToListAsync();
        if (failures.Count == 0) return false;

        return failures.Sum(f => f.FailedAttempts) >= opts.LockoutFailedAttempts
            && failures.Max(f => f.LastFailedAt) >= now.AddMinutes(-opts.LockoutMinutes);
    }

    /// <summary>Lockout gate shared by send and check. Logs in both modes; blocks only when enforced.</summary>
    private async Task<bool> ShouldBlockLockedOutAsync(string mobileNumber, string purpose, string operation)
    {
        if (!await IsLockedOutAsync(mobileNumber)) return false;

        var enforced = otpSecurityOptions.Value.IsEnforced;
        logger.LogWarning("OTP lockout {Outcome}: {Operation} for {Mobile} ({Purpose})",
            enforced ? "blocked" : "would block (LogOnly)", operation, MaskMobile(mobileNumber), purpose);
        return enforced;
    }

    // 

    public async Task SendOtpAsync(string mobileNumber, string purpose)
    {
        // Reviewer bypass: never send a real SMS to the configured reviewer number and don't
        // persist an OtpRequests row. The reviewer types the fixed configured OTP, which is
        // accepted directly in VerifyOtpAsync/ConsumeOtpAsync. This keeps store-review flows
        // (login and OTP-gated coupon redemption) self-contained without SMS delivery.
        if (IsReviewerBypassSend(mobileNumber, purpose))
            return;

        if (await ShouldBlockLockedOutAsync(mobileNumber, purpose, "send"))
            throw new OtpRateLimitedException(mobileNumber);

        // Rate limit: max 3 OTP requests per number+purpose within a 10-minute window
        var windowStart = DateTime.UtcNow.AddMinutes(-10);
        var recentCount = await db.OtpRequests
            .CountAsync(o => o.MobileNumber == mobileNumber
                          && o.Purpose      == purpose
                          && o.CreatedAt    >= windowStart);
        if (recentCount >= 3)
            throw new OtpRateLimitedException(mobileNumber);

        // Daily cap across all purposes: bounds total guesses per mobile per day (and SMS cost).
        var opts     = otpSecurityOptions.Value;
        var dayStart = DateTime.UtcNow.AddHours(-24);
        var dayCount = await db.OtpRequests
            .CountAsync(o => o.MobileNumber == mobileNumber && o.CreatedAt >= dayStart);
        if (dayCount >= opts.MaxSendsPerDay)
        {
            logger.LogWarning("OTP daily cap {Outcome}: {Count} sends in 24h for {Mobile} ({Purpose})",
                opts.IsEnforced ? "blocked" : "would block (LogOnly)", dayCount, MaskMobile(mobileNumber), purpose);
            if (opts.IsEnforced)
                throw new OtpRateLimitedException(mobileNumber);
        }

        // Expire any existing active OTPs for the same number/purpose
        var existing = await db.OtpRequests
            .Where(o => o.MobileNumber == mobileNumber
                     && o.Purpose == purpose
                     && !o.IsUsed
                     && o.ExpiresAt > DateTime.UtcNow)
            .ToListAsync();
        foreach (var o in existing) o.IsUsed = true;

        var otpCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
        var text = purpose == "RedemptionConfirm"
            ? $"Ο κωδικός επιβεβαίωσης παραλαβής δώρου είναι {otpCode}"
            : purpose == "MemberRegister"
            ? $"KΩΔIKOΣ  {otpCode}. ME THN EΓΓPAΦH ΣAΣ AΠOΔEXEΣTE TOYΣ OPOYΣ TOY ΠPOΓPAMMATOΣ. ΛEΠTOMEPEIEΣ: {configuration["Brand:WebsiteUrl"] ?? new BrandOptions().WebsiteUrl}"
            : $"Ο κωδικός επαλήθευσής σας είναι {otpCode}";
        // Send the SMS first — only persist (and count against the rate limit) an OTP that
        // was actually accepted by the provider. Otherwise a delivery failure would silently
        // burn one of the 3 allowed attempts per 10-minute window on a code the user never got.
        var (delivered, providerMessageId) = await smsSender.SendTrackedAsync(mobileNumber, text);
        if (!delivered)
            throw new OtpDeliveryFailedException(mobileNumber);

        db.OtpRequests.Add(new OtpRequest
        {
            MobileNumber = mobileNumber,
            OtpCode      = otpCode,
            Purpose      = purpose,
            ExpiresAt    = DateTime.UtcNow.AddMinutes(5),
            ProviderMessageId = providerMessageId
        });
        await db.SaveChangesAsync();
    }

    public Task<(bool valid, string? error)> VerifyOtpAsync(
        string mobileNumber, string otpCode, string purpose) =>
        // Read-only pre-check for client UX only. Does NOT mark the OTP as used —
        // actual consumption happens exactly once, atomically, in ConsumeOtpAsync,
        // which is invoked by MemberLoginAsync / member registration. This prevents
        // the "verify then separately login" flow from letting the login step skip
        // OTP validation entirely. Wrong guesses still count towards the code's limit.
        CheckOtpAsync(mobileNumber, otpCode, purpose, consume: false);

    public Task<(bool valid, string? error)> ConsumeOtpAsync(
        string mobileNumber, string otpCode, string purpose) =>
        CheckOtpAsync(mobileNumber, otpCode, purpose, consume: true);

    /// <summary>
    /// Brute-force-safe OTP check. An attempt slot is reserved on the active code with a single
    /// conditional UPDATE <em>before</em> the code is compared, so parallel requests can never get
    /// more than <c>MaxAttemptsPerCode</c> comparisons. A correct code refunds its slot (the published
    /// app calls verify and then login with the same code); a wrong one burns the code at the limit.
    /// </summary>
    private async Task<(bool valid, string? error)> CheckOtpAsync(
        string mobileNumber, string otpCode, string purpose, bool consume)
    {
        if (IsReviewerBypassSend(mobileNumber, purpose))
            return CheckReviewerOtp(mobileNumber, otpCode);

        var operation = consume ? "consume" : "verify";
        if (await ShouldBlockLockedOutAsync(mobileNumber, purpose, operation))
            return (false, TooManyRequests);

        var opts = otpSecurityOptions.Value;
        var max  = opts.MaxAttemptsPerCode;
        var now  = DateTime.UtcNow;

        var active = db.OtpRequests.Where(o =>
            o.MobileNumber == mobileNumber &&
            o.Purpose      == purpose      &&
            !o.IsUsed                      &&
            o.ExpiresAt    > now);

        var reservable = opts.IsEnforced ? active.Where(o => o.FailedAttempts < max) : active;
        var reserved   = await reservable.ExecuteUpdateAsync(s =>
            s.SetProperty(o => o.FailedAttempts, o => o.FailedAttempts + 1));
        if (reserved == 0)
            return (false, InvalidOrExpiredOtp);

        var matching = active.Where(o => o.OtpCode == otpCode);
        var matched  = consume
            ? await matching.ExecuteUpdateAsync(s => s.SetProperty(o => o.IsUsed, true)) > 0
            : await matching.AnyAsync();

        if (matched)
        {
            await db.OtpRequests
                .Where(o => o.MobileNumber == mobileNumber && o.Purpose == purpose
                         && o.OtpCode == otpCode && o.ExpiresAt > now && o.FailedAttempts > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.FailedAttempts, o => o.FailedAttempts - 1));
            return (true, null);
        }

        await active.ExecuteUpdateAsync(s => s.SetProperty(o => o.LastFailedAt, (DateTime?)now));
        logger.LogInformation("OTP wrong code: {Operation} for {Mobile} ({Purpose})",
            operation, MaskMobile(mobileNumber), purpose);

        var exhausted = active.Where(o => o.FailedAttempts >= max);
        if (opts.IsEnforced)
        {
            if (await exhausted.ExecuteUpdateAsync(s => s.SetProperty(o => o.IsUsed, true)) > 0)
                logger.LogWarning("OTP code invalidated after {Attempts} wrong codes for {Mobile} ({Purpose})",
                    max, MaskMobile(mobileNumber), purpose);
        }
        else if (await active.AnyAsync(o => o.FailedAttempts == max))
        {
            logger.LogWarning("OTP code would be invalidated (LogOnly) after {Attempts} wrong codes for {Mobile} ({Purpose})",
                max, MaskMobile(mobileNumber), purpose);
        }

        return (false, InvalidOrExpiredOtp);
    }

    // 

    public async Task<bool> MemberExistsAsync(int companyId, string mobileNumber) =>
        await db.Members.AnyAsync(m => m.CompanyId == companyId
                                    && m.MobileNumber == mobileNumber
                                    && m.IsActive);

    public async Task<(MemberAuthResponse? data, string? error)> MemberLoginAsync(
        int companyId, string mobileNumber, string otpCode)
    {
        // CRITICAL: without this check, anyone who knows an active member's mobile number
        // (and companyId, which is a constant per deployment) could obtain a fully valid
        // JWT + refresh token for that member with no OTP proof whatsoever.
        var (otpValid, otpError) = await ConsumeOtpAsync(mobileNumber, otpCode, "MemberLogin");
        if (!otpValid) return (null, otpError);

        var member = await db.Members
            .FirstOrDefaultAsync(m => m.CompanyId == companyId
                                   && m.MobileNumber == mobileNumber
                                   && m.IsActive);
        if (member is null) return (null, "MemberNotFound");

        var tokens = await IssueMemberTokensAsync(member.Id);
        return tokens is null ? (null, "MemberNotFound") : (tokens, null);
    }

    public async Task<MemberAuthResponse?> IssueMemberTokensAsync(int memberId)
    {
        var member = await db.Members
            .FirstOrDefaultAsync(m => m.Id == memberId && m.IsActive);
        if (member is null) return null;

        var accessToken = GenerateMemberToken(member);
        var (refreshToken, _) = await GenerateAndStoreMemberRefreshTokenAsync(member);
        var accessExpiresAt = DateTime.UtcNow.AddHours(1);
        return new MemberAuthResponse(
            accessToken,
            member.Id,
            member.MobileNumber,
            member.FirstName,
            member.LastName,
            member.TotalUsablePoints,
            member.CompanyId,
            refreshToken,
            accessExpiresAt);
    }

    // 
    public async Task<AuthTokenResponse?> OperatorLoginAsync(OperatorLoginRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null || !user.IsActive) return null;

        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded) return null;

        var roles = await userManager.GetRolesAsync(user);
        var token = GenerateOperatorToken(user, roles);
        var (refreshToken, refreshExpiresAt) = await GenerateAndStoreAppUserRefreshTokenAsync(user);
        var accessExpiresAt = DateTime.UtcNow.AddHours(1);
        return new AuthTokenResponse(token, user.UserType, user.CompanyId, refreshToken, accessExpiresAt);
    }

    public async Task<(bool success, string? error, string? setPasswordToken)> InviteOperatorAsync(
        InviteOperatorRequest request)
    {
        if (await userManager.FindByEmailAsync(request.Email) is not null)
            return (false, "EmailAlreadyExists", null);

        var user = new AppUser
        {
            UserName  = request.Email,
            Email     = request.Email,
            FirstName = request.FirstName,
            LastName  = request.LastName,
            UserType  = "Operator",
            CompanyId = request.CompanyId,
            IsActive  = false   // activated when they set their password
        };

        // Random placeholder β€” user must set password via the token
        var placeholder = $"Invite_{Guid.NewGuid():N}!1A";
        var created = await userManager.CreateAsync(user, placeholder);
        if (!created.Succeeded)
            return (false, string.Join("; ", created.Errors.Select(e => e.Description)), null);

        await userManager.AddToRoleAsync(user, "Operator");

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        return (true, null, token);
        // TODO: email the (request.Email, token) pair so the operator can call SetPassword
    }

    public async Task<(bool success, string? error, OperatorDto? dto)> CreateOperatorDirectAsync(
        CreateOperatorRequest request)
    {
        if (await userManager.FindByEmailAsync(request.Email) is not null)
            return (false, "EmailAlreadyExists", null);

        var user = new AppUser
        {
            UserName  = request.Email,
            Email     = request.Email,
            FirstName = request.FirstName,
            LastName  = request.LastName,
            UserType  = "Operator",
            CompanyId = request.CompanyId,
            IsActive  = true
        };

        var created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
            return (false, string.Join("; ", created.Errors.Select(e => e.Description)), null);

        await userManager.AddToRoleAsync(user, "Operator");

        var dto = new OperatorDto(user.Id, user.Email!, user.FirstName, user.LastName,
            user.UserType, user.CompanyId, null, null, user.IsActive);
        return (true, null, dto);
    }

    public async Task<(bool success, string? error, OperatorDto? dto)> CreateCashierDirectAsync(
        CreateCashierRequest request)
    {
        if (await userManager.FindByEmailAsync(request.Email) is not null)
            return (false, "EmailAlreadyExists", null);

        var storeName = await db.Stores
            .Where(s => s.Id == request.StoreId && s.CompanyId == request.CompanyId)
            .Select(s => s.BusinessName)
            .FirstOrDefaultAsync();

        if (storeName is null)
            return (false, "StoreNotFound", null);

        var user = new AppUser
        {
            UserName  = request.Email,
            Email     = request.Email,
            FirstName = request.FirstName,
            LastName  = request.LastName,
            UserType  = "CashierPos",
            CompanyId = request.CompanyId,
            StoreId   = request.StoreId,
            IsActive  = true
        };

        var created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
            return (false, string.Join("; ", created.Errors.Select(e => e.Description)), null);

        await userManager.AddToRoleAsync(user, "CashierPos");

        var dto = new OperatorDto(user.Id, user.Email!, user.FirstName, user.LastName,
            user.UserType, user.CompanyId, user.StoreId, storeName, user.IsActive);
        return (true, null, dto);
    }

    public async Task<(bool success, string? resetToken)> ForgotPasswordAsync(string email)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            return (true, null);   // don't leak whether the email exists

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        // TODO: send email with token
        return (true, token);
    }

    public async Task<(bool success, string? error)> SetPasswordAsync(SetPasswordRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null) return (false, "UserNotFound");

        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
            return (false, string.Join("; ", result.Errors.Select(e => e.Description)));

        // Activate the account on first password set (invite flow)
        if (!user.IsActive)
        {
            user.IsActive = true;
            await userManager.UpdateAsync(user);
        }
        return (true, null);
    }

    public async Task<(bool success, string? error)> ChangePasswordAsync(
        string userId, ChangePasswordRequest request)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null) return (false, "UserNotFound");

        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return (false, string.Join("; ", result.Errors.Select(e => e.Description)));

        return (true, null);
    }

    // Token generation

    private string GenerateOperatorToken(AppUser user, IList<string> roles)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub,   user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti,   Guid.NewGuid().ToString()),
            new("userType",  user.UserType),
            new("companyId", user.CompanyId?.ToString() ?? string.Empty)
        };
        if (user.StoreId.HasValue)
            claims.Add(new Claim("storeId", user.StoreId.Value.ToString()));
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

        return BuildToken(claims, TimeSpan.FromHours(1));
    }

    private string GenerateMemberToken(Member member)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub,   member.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti,   Guid.NewGuid().ToString()),
            new("userType",  "Member"),
            new("companyId", member.CompanyId.ToString()),
            new("memberId",  member.Id.ToString()),
            new("mobile",    member.MobileNumber),
            new(ClaimTypes.Role, "Member")
        };

        return BuildToken(claims, TimeSpan.FromHours(1));
    }

    private string BuildToken(IEnumerable<Claim> claims, TimeSpan lifetime)
    {
        var key   = new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes(configuration["Jwt:Key"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now   = DateTime.UtcNow;

        var token = new JwtSecurityToken(
            issuer:             configuration["Jwt:Issuer"],
            audience:           configuration["Jwt:Audience"],
            claims:             claims,
            notBefore:          now,
            expires:            now.Add(lifetime),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    // -------------------- Refresh token helpers --------------------

    private static string ToBase64Url(byte[] input) => Convert.ToBase64String(input)
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');

    private static string HashToken(string token)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(token);
        var hash = sha.ComputeHash(bytes);
        return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
    }

    private async Task<(string rawToken, DateTime expiresAt)> GenerateAndStoreMemberRefreshTokenAsync(Member member)
    {
        var raw = ToBase64Url(RandomNumberGenerator.GetBytes(32));
        var hash = HashToken(raw);
        var expires = DateTime.UtcNow.AddDays(30);
        var entity = new MemberRefreshToken
        {
            MemberId = member.Id,
            TokenHash = hash,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = expires
        };
        db.MemberRefreshTokens.Add(entity);
        await db.SaveChangesAsync();
        return (raw, expires);
    }

    private async Task<(string rawToken, DateTime expiresAt)> GenerateAndStoreAppUserRefreshTokenAsync(AppUser user)
    {
        var raw = ToBase64Url(RandomNumberGenerator.GetBytes(32));
        var hash = HashToken(raw);
        var expires = DateTime.UtcNow.AddDays(30);
        var entity = new AppUserRefreshToken
        {
            AppUserId = user.Id,
            TokenHash = hash,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = expires
        };
        db.AppUserRefreshTokens.Add(entity);
        await db.SaveChangesAsync();
        return (raw, expires);
    }

    public async Task<MemberAuthResponse?> RefreshMemberTokenAsync(string refreshToken)
    {
        var hash = HashToken(refreshToken);
        var now = DateTime.UtcNow;

        // Atomically claim the token: only succeeds if it is currently unrevoked and unexpired.
        // A single UPDATE ... WHERE RevokedAt IS NULL guarantees at most one concurrent request wins.
        var rowsUpdated = await db.MemberRefreshTokens
            .Where(t => t.TokenHash == hash && t.RevokedAt == null && t.ExpiresAt >= now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now));

        if (rowsUpdated == 0)
        {
            // Token missing, already used, or expired -> possible replay/reuse; revoke all as defensive measure.
            var tokenRow = await db.MemberRefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
            if (tokenRow is not null)
            {
                var all = await db.MemberRefreshTokens.Where(t => t.MemberId == tokenRow.MemberId && t.RevokedAt == null).ToListAsync();
                foreach (var t in all) t.RevokedAt = now;
                await db.SaveChangesAsync();
            }
            return null;
        }

        var claimedTokenRow = await db.MemberRefreshTokens.FirstAsync(t => t.TokenHash == hash);
        var member = await db.Members.FindAsync(claimedTokenRow.MemberId);
        if (member is null) return null;
        var (newRaw, newExpires) = await GenerateAndStoreMemberRefreshTokenAsync(member);
        claimedTokenRow.ReplacedByTokenHash = HashToken(newRaw);
        await db.SaveChangesAsync();

        var accessToken = GenerateMemberToken(member);
        var accessExpiresAt = DateTime.UtcNow.AddHours(1);
        return new MemberAuthResponse(accessToken, member.Id, member.MobileNumber, member.FirstName, member.LastName, member.TotalUsablePoints, member.CompanyId, newRaw, accessExpiresAt);
    }

    public async Task<AuthTokenResponse?> RefreshOperatorTokenAsync(string refreshToken)
    {
        var hash = HashToken(refreshToken);
        var now = DateTime.UtcNow;

        // Atomically claim the token: only succeeds if it is currently unrevoked and unexpired.
        var rowsUpdated = await db.AppUserRefreshTokens
            .Where(t => t.TokenHash == hash && t.RevokedAt == null && t.ExpiresAt >= now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now));

        if (rowsUpdated == 0)
        {
            // Token missing, already used, or expired -> possible replay/reuse; revoke all as defensive measure.
            var tokenRow = await db.AppUserRefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
            if (tokenRow is not null)
            {
                var all = await db.AppUserRefreshTokens.Where(t => t.AppUserId == tokenRow.AppUserId && t.RevokedAt == null).ToListAsync();
                foreach (var t in all) t.RevokedAt = now;
                await db.SaveChangesAsync();
            }
            return null;
        }

        var claimedTokenRow = await db.AppUserRefreshTokens.FirstAsync(t => t.TokenHash == hash);
        var user = await userManager.FindByIdAsync(claimedTokenRow.AppUserId);
        if (user is null || !user.IsActive) return null;

        var (newRaw, newExpires) = await GenerateAndStoreAppUserRefreshTokenAsync(user);
        claimedTokenRow.ReplacedByTokenHash = HashToken(newRaw);
        await db.SaveChangesAsync();

        var roles = await userManager.GetRolesAsync(user);
        var accessToken = GenerateOperatorToken(user, roles);
        var accessExpiresAt = DateTime.UtcNow.AddHours(1);
        return new AuthTokenResponse(accessToken, user.UserType, user.CompanyId, newRaw, accessExpiresAt);
    }

    public async Task LogoutMemberAsync(int memberId, string? refreshToken = null)
    {
        if (!string.IsNullOrEmpty(refreshToken))
        {
            // Revoke only the specific refresh token this session/logout call is for.
            // A logout captured offline and retried later must not be able to kill a
            // different, newer session the member has since logged into (MOB-003).
            var hash = HashToken(refreshToken);
            var token = await db.MemberRefreshTokens
                .FirstOrDefaultAsync(t => t.MemberId == memberId && t.TokenHash == hash && t.RevokedAt == null);
            if (token is not null)
            {
                token.RevokedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            return;
        }

        var active = await db.MemberRefreshTokens.Where(t => t.MemberId == memberId && t.RevokedAt == null).ToListAsync();
        foreach (var t in active) t.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task LogoutOperatorAsync(string userId)
    {
        var active = await db.AppUserRefreshTokens.Where(t => t.AppUserId == userId && t.RevokedAt == null).ToListAsync();
        foreach (var t in active) t.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task<StaffDeleteResult> DeleteStaffUserAsync(string userId)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || user.DeletedAt is not null) return StaffDeleteResult.NotFound;
        if (user.UserType is not ("Operator" or "CashierPos")) return StaffDeleteResult.NotAllowed;

        if (!await IsReferencedAsync(userId))
        {
            try
            {
                var deleted = await userManager.DeleteAsync(user);
                if (deleted.Succeeded) return StaffDeleteResult.Deleted;
            }
            catch (DbUpdateException)
            {
                // A record referencing the user was written between the check and the delete —
                // fall back to anonymising so that record keeps a valid FK.
                await db.Entry(user).ReloadAsync();
            }
        }

        return await AnonymiseStaffUserAsync(user) ? StaffDeleteResult.Anonymised : StaffDeleteResult.Failed;
    }

    private async Task<bool> IsReferencedAsync(string userId) =>
        await db.MemberTransactions.AnyAsync(t => t.CreatedByUserId == userId)
        || await db.Redemptions.AnyAsync(r => r.RedeemedByUserId == userId)
        || await db.SpecialOfferCoupons.AnyAsync(c => c.RedeemedByUserId == userId)
        || await db.Campaigns.AnyAsync(c => c.CreatedByUserId == userId)
        || await db.BannedVats.AnyAsync(b => b.CreatedByUserId == userId)
        || await db.LegalDocuments.AnyAsync(d => d.UpdatedByUserId == userId)
        || await db.MemberConsentEvents.AnyAsync(e => e.ActorUserId == userId)
        || await db.AuditLogs.AnyAsync(a => a.UserId == userId);

    private async Task<bool> AnonymiseStaffUserAsync(AppUser user)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();

        var placeholder = $"deleted-{user.Id}@deleted.invalid";
        user.FirstName            = null;
        user.LastName             = null;
        user.Email                = placeholder;
        user.UserName             = placeholder;
        user.EmailConfirmed       = false;
        user.PhoneNumber          = null;
        user.PhoneNumberConfirmed = false;
        user.PasswordHash         = null;
        user.TwoFactorEnabled     = false;
        user.IsActive             = false;
        user.LockoutEnabled       = true;
        user.LockoutEnd           = DateTimeOffset.MaxValue;
        user.DeletedAt            = DateTime.UtcNow;

        // Also persists the fields above (and normalises the new email / user name).
        var updated = await userManager.UpdateSecurityStampAsync(user);
        if (!updated.Succeeded) return false;

        var roles = await userManager.GetRolesAsync(user);
        if (roles.Count > 0)
        {
            var removed = await userManager.RemoveFromRolesAsync(user, roles);
            if (!removed.Succeeded) return false;
        }

        var tokens = await db.AppUserRefreshTokens.Where(t => t.AppUserId == user.Id && t.RevokedAt == null).ToListAsync();
        foreach (var t in tokens) t.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        await transaction.CommitAsync();
        return true;
    }
}


