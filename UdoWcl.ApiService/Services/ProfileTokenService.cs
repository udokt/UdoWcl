using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class ProfileTokenService(
    AppDbContext db,
    ISmsSender smsSender,
    IConsentService consentService,
    IConsentActorAccessor consentActorAccessor,
    IConfiguration configuration) : IProfileTokenService
{
    public async Task<Guid> CreateAndSendAsync(int memberId, int companyId)
    {
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == memberId && m.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Member {memberId} not found");

        // Deactivate any previous unused tokens for this member
        var old = await db.MemberProfileTokens
            .Where(t => t.MemberId == memberId && !t.IsUsed)
            .ToListAsync();
        foreach (var t in old) t.IsUsed = true;

        var token = new MemberProfileToken
        {
            MemberId  = memberId,
            CompanyId = companyId,
            CreatedAt = DateTime.UtcNow
        };
        db.MemberProfileTokens.Add(token);
        await db.SaveChangesAsync();

        var webBase = configuration["WebBaseUrl"]?.TrimEnd('/')
            ?? throw new InvalidOperationException("WebBaseUrl is not configured");
        var link    = $"{webBase}/join/{token.Token}";

        // GSM-7 
        var text = $"ΣYΓXAPHTHPIA! ΓIA NA OΛOKΛHPΩΣEIΣ THN EΓΓPAΦH ΣOY MΠEΣ EΔΩ: {link}";
        await smsSender.SendAsync(member.MobileNumber, text);

        return token.Token;
    }

    public async Task<ProfileTokenInfoDto?> GetInfoAsync(Guid token)
    {
        var pt = await db.MemberProfileTokens
            .Include(t => t.Member)
            .ThenInclude(m => m.Company)
            .FirstOrDefaultAsync(t => t.Token == token);

        if (pt is null || pt.IsUsed) return null;

        var m = pt.Member;
        return new ProfileTokenInfoDto(
            pt.Token,
            m.Id,
            m.CompanyId,
            m.Company.Name,
            m.Company.ProgramName,
            m.MobileNumber,
            m.FirstName,
            m.LastName,
            m.Email,
            m.BirthDate,
            m.PostCode,
            m.City,
            m.Address,
            m.ProfileCompleted
        );
    }

    public async Task<(bool success, string? error)> CompleteAsync(Guid token, CompleteProfileRequest req)
    {
        var pt = await db.MemberProfileTokens
            .Include(t => t.Member)
            .FirstOrDefaultAsync(t => t.Token == token);

        if (pt is null || pt.IsUsed)
            return (false, "TokenInvalidOrAlreadyUsed");

        var m = pt.Member;
        m.FirstName       = req.FirstName;
        m.LastName        = req.LastName;
        m.Email           = req.Email;
        m.BirthDate       = req.BirthDate.HasValue
                            ? DateTime.SpecifyKind(req.BirthDate.Value, DateTimeKind.Utc)
                            : null;
        m.PostCode        = req.PostCode;
        m.City            = req.City;
        m.Address         = req.Address;

        // The /join/{token} page is an enrolment moment: record the declared position on every
        // channel, and stamp the policy version the member actually saw.
        var actor = consentActorAccessor.Current;
        await consentService.ApplyAsync(m, new ConsentDecision
        {
            Sms = req.ConsentSms,
            Email = req.ConsentEmail,
            Viber = req.ConsentViber,
            Source = ConsentSource.ProfileCompletion,
            ActorType = ConsentActorType.Member,
            IpAddress = actor.IpAddress,
            RecordUnchanged = true
        });

        m.ProfileCompleted = true;

        pt.IsUsed = true;
        await db.SaveChangesAsync();

        return (true, null);
    }
}
