using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

/// <summary>
/// Anonymous unsubscribe endpoint linked from every marketing email.
/// <para>
/// GET only renders a confirmation page (mail scanners pre-fetch links and must not revoke
/// consent); POST performs the opt-out. POST is also the RFC 8058 one-click target that
/// Gmail/Yahoo call from the <c>List-Unsubscribe-Post</c> header. Consent is revoked through
/// <see cref="IConsentService"/> so the change is recorded in the consent history.
/// </para>
/// </summary>
[Route(UnsubscribeLinkService.RoutePath)]
[AllowAnonymous]
public class UnsubscribeController(
    AppDbContext db,
    IConsentService consentService,
    IConsentActorAccessor actorAccessor,
    IUnsubscribeLinkService links,
    ILogger<UnsubscribeController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Confirm([FromQuery(Name = "t")] string? token)
    {
        if (!links.TryValidateEmailToken(token, out var memberId))
            return Html(HttpStatusCode.BadRequest, "Μη έγκυρος σύνδεσμος",
                "<p>Ο σύνδεσμος διαγραφής δεν είναι έγκυρος.</p>");

        var companyName = await db.Members
            .Where(m => m.Id == memberId)
            .Select(m => m.Company.Name)
            .FirstOrDefaultAsync();

        var from = string.IsNullOrWhiteSpace(companyName) ? "" : $" από {WebUtility.HtmlEncode(companyName)}";
        var action = $"?t={Uri.EscapeDataString(token!)}";
        return Html(HttpStatusCode.OK, "Διαγραφή από τη λίστα email",
            $"""
            <p>Θέλετε να σταματήσετε να λαμβάνετε προωθητικά email{from};</p>
            <form method="post" action="{WebUtility.HtmlEncode(action)}">
              <button type="submit" style="padding:10px 20px;font-size:16px">Διαγραφή</button>
            </form>
            """);
    }

    [HttpPost]
    public async Task<IActionResult> Unsubscribe([FromQuery(Name = "t")] string? token, CancellationToken ct)
    {
        if (!links.TryValidateEmailToken(token, out var memberId))
            return Html(HttpStatusCode.BadRequest, "Μη έγκυρος σύνδεσμος",
                "<p>Ο σύνδεσμος διαγραφής δεν είναι έγκυρος.</p>");

        // One retry covers a concurrent write to the same member (xmin concurrency token).
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await RevokeEmailConsentAsync(memberId, ct);
                break;
            }
            catch (DbUpdateConcurrencyException) when (attempt == 1)
            {
                db.ChangeTracker.Clear();
            }
        }

        // Same response whether or not the member exists, so the endpoint reveals nothing.
        return Html(HttpStatusCode.OK, "Η διαγραφή ολοκληρώθηκε",
            "<p>Δεν θα λαμβάνετε πλέον προωθητικά email. Μπορείτε να αλλάξετε αυτή τη ρύθμιση οποτεδήποτε από την εφαρμογή.</p>");
    }

    private async Task RevokeEmailConsentAsync(int memberId, CancellationToken ct)
    {
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null || !member.ConsentEmail)
            return;

        var actor = actorAccessor.Current;
        await consentService.ApplyAsync(member, new ConsentDecision
        {
            Email = false,
            Source = ConsentSource.EmailUnsubscribe,
            ActorType = ConsentActorType.Member,
            IpAddress = actor.IpAddress,
            Notes = "Unsubscribe link in marketing email"
        }, ct);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Member {MemberId} unsubscribed from marketing email via link", memberId);
    }

    private ContentResult Html(HttpStatusCode status, string title, string body) => new()
    {
        StatusCode = (int)status,
        ContentType = "text/html; charset=utf-8",
        Content = $"""
            <!DOCTYPE html>
            <html lang="el"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="robots" content="noindex"><title>{title}</title></head>
            <body style="font-family:sans-serif;max-width:480px;margin:40px auto;padding:0 16px">
            <h2>{title}</h2>
            {body}
            </body></html>
            """
    };
}
