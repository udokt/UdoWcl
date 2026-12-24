using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Awards birthday bonus points to members whose birthday is today (month + day match).
/// Uses the company's active PointsRule with TriggerType == "Birthday".
/// Runs daily at 00:05 UTC.
/// </summary>
public class BirthdayPointsJob(AppDbContext db, ILogger<BirthdayPointsJob> logger, ISmsSender smsSender, IPointsEngine pointsEngine)
{
    public async Task RunAsync()
    {
        var today = DateTime.UtcNow;

        var members = await db.Members
            .Where(m => m.IsActive
                     && !m.IsPendingDeletion
                     && m.BirthDate.HasValue
                     && m.BirthDate.Value.Month == today.Month
                     && m.BirthDate.Value.Day   == today.Day)
            .ToListAsync();

        if (members.Count == 0)
        {
            logger.LogInformation("BirthdayPointsJob: no birthdays today ({Month}/{Day})", today.Month, today.Day);
            return;
        }

        logger.LogInformation("BirthdayPointsJob: {Count} birthday member(s) found for {Month}/{Day}",
            members.Count, today.Month, today.Day);

        var rules = await db.PointsRules
            .Where(r => r.TriggerType == "Birthday"
                     && r.IsActive
                     && (r.ValidFrom == null || r.ValidFrom <= today)
                     && (r.ValidTo   == null || r.ValidTo   >= today))
            .ToListAsync();

        logger.LogInformation("BirthdayPointsJob: {Count} active Birthday rule(s) found across all companies",
            rules.Count);

        var ruleByCompany = rules.ToDictionary(r => r.CompanyId);

        // Active scheme per company, passed to ApplyDeltaAsync so each award gets its expiry
        // lot and tier evaluation without one scheme query per member.
        var ruleCompanyIds = ruleByCompany.Keys.ToList();
        var schemeByCompany = await db.RewardSchemes
            .AsNoTracking()
            .Where(s => ruleCompanyIds.Contains(s.CompanyId) && s.IsActive)
            .ToDictionaryAsync(s => s.CompanyId);

        // Batch the "already awarded this year" dedup check into a single query
        // instead of one AnyAsync round trip per birthday member.
        var thisYearStart = new DateTime(today.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var memberIds = members.Select(m => m.Id).ToList();
        var alreadyAwardedMemberIds = (await db.MemberTransactions
            .Where(t => memberIds.Contains(t.MemberId)
                     && t.TransactionKind == "BirthdayBonus"
                     && t.CreatedAt       >= thisYearStart)
            .Select(t => t.MemberId)
            .Distinct()
            .ToListAsync())
            .ToHashSet();

        const int chunkSize = 500;
        var processedInChunk = 0;

        foreach (var member in members)
        {
            logger.LogInformation(
                "BirthdayPointsJob: processing member {MemberId} (company {CompanyId}, mobile {Mobile})",
                member.Id, member.CompanyId, member.MobileNumber);

            if (!ruleByCompany.TryGetValue(member.CompanyId, out var rule))
            {
                logger.LogWarning(
                    "BirthdayPointsJob: skipped member {MemberId} — no active Birthday PointsRule for company {CompanyId}",
                    member.Id, member.CompanyId);
                continue;
            }

            if (alreadyAwardedMemberIds.Contains(member.Id))
            {
                logger.LogInformation(
                    "BirthdayPointsJob: skipped member {MemberId} — birthday bonus already awarded this year",
                    member.Id);
                continue;
            }

            try
            {
                var points = rule.BonusPoints > 0
                    ? rule.BonusPoints
                    : (int)(rule.BasePointsPerUnit * rule.Multiplier);

                // Funnel the balance mutation + audit transaction + expiry scheduling through
                // the single authoritative primitive so birthday bonuses stay consistent with
                // every other point-earning flow.
                schemeByCompany.TryGetValue(member.CompanyId, out var scheme);
                await pointsEngine.ApplyDeltaAsync(member, points, "BirthdayBonus",
                    notes: "Χρόνια Πολλά!", pointsRuleId: rule.Id, scheduleExpiry: true, scheme: scheme);

                processedInChunk++;
                if (processedInChunk >= chunkSize)
                {
                    await db.SaveChangesAsync();
                    processedInChunk = 0;
                }

                logger.LogInformation("BirthdayPointsJob: awarded {Points} pts to member {MemberId}",
                    points, member.Id);

                if (!string.IsNullOrEmpty(member.MobileNumber))
                {
                    try
                    {
                        await smsSender.SendAsync(member.MobileNumber,
                            $"ΧΡΟΝΙΑ ΠΟΛΛΑ! ΓΙΑ ΤΑ ΓΕΝΕΘΛΙΑ ΣΟΥ ΣΟΥ ΠΡΟΣΦΕΡΟΥΜΕ ΔΩΡΟ {points} ΠΟΝΤΟΥΣ!");
                    }
                    catch (Exception smsEx)
                    {
                        logger.LogError(smsEx, "BirthdayPointsJob: failed to send SMS for member {MemberId}", member.Id);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "BirthdayPointsJob: failed for member {MemberId}", member.Id);
            }
        }

        if (processedInChunk > 0)
            await db.SaveChangesAsync();
    }
}
