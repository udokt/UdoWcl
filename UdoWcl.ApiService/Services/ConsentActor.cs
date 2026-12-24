using System.Security.Claims;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>Who is making a consent change, and from where.</summary>
public sealed record ConsentActor(
    ConsentActorType ActorType,
    string? ActorUserId,
    string? IpAddress)
{
    /// <summary>Used by background jobs and migrations, which have no request context.</summary>
    public static readonly ConsentActor System = new(ConsentActorType.System, null, null);
}

/// <summary>
/// Resolves the acting party for consent events. Abstracted so services stay testable and so
/// background jobs can supply <see cref="ConsentActor.System"/> explicitly.
/// </summary>
public interface IConsentActorAccessor
{
    ConsentActor Current { get; }
}

public sealed class HttpConsentActorAccessor(IHttpContextAccessor httpContextAccessor) : IConsentActorAccessor
{
    public ConsentActor Current
    {
        get
        {
            var http = httpContextAccessor.HttpContext;
            if (http is null)
                return ConsentActor.System;

            var ip = http.Connection.RemoteIpAddress?.ToString();
            var user = http.User;

            if (user?.Identity?.IsAuthenticated != true)
                return new ConsentActor(ConsentActorType.Member, null, ip);

            // A caller holding only the Member role is acting on their own behalf; anyone with a
            // staff role is acting on the member's behalf and must be identified individually.
            var isStaff = user.IsInRole("Operator")
                          || user.IsInRole("PlatformAdmin")
                          || user.IsInRole("CashierPos");

            if (!isStaff)
                return new ConsentActor(ConsentActorType.Member, null, ip);

            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
            return new ConsentActor(ConsentActorType.AppUser, userId, ip);
        }
    }
}
