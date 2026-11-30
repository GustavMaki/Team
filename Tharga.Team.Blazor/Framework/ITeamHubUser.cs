using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// The caller of a SignalR hub with the toolkit's claims issued, for a host whose hubs run behind Azure SignalR Service with
/// <see cref="TeamClaims.ForTransport"/> (Tharga/Team#595).
/// </summary>
/// <remarks>
/// A hub connection's <see cref="HubCallerContext.User"/> is the user the access token carried, and it cannot be replaced
/// once the connection is made. With the transport filter that user carries no team scopes and no system scopes, so a check
/// on it, such as <see cref="TeamScopeGate.HasSystemScope"/>, would refuse. Read the caller through this instead. A caller
/// that was not transported is returned as it is, so the same hub works with or without Azure SignalR.
/// <para>
/// <see cref="ITeamGrantService.HasTeamScopeAsync"/> already answers correctly for a transported caller, since it issues the
/// claims for the team it is asked about when the caller holds none for it.
/// </para>
/// </remarks>
public interface ITeamHubUser
{
    /// <summary>
    /// <paramref name="context"/>'s user with its team claims, issued once per connection and then kept for it.
    /// </summary>
    /// <remarks>
    /// Kept for the life of the connection, so a change to the caller's access reaches a hub at its next connection, unlike a
    /// Blazor circuit, which revalidates on an interval.
    /// </remarks>
    ValueTask<ClaimsPrincipal> GetAsync(HubCallerContext context);
}

internal sealed class TeamHubUser(IServiceProvider services) : ITeamHubUser
{
    private static readonly object ItemKey = new();

    public async ValueTask<ClaimsPrincipal> GetAsync(HubCallerContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!TeamClaims.IsTransported(context.User)) return context.User;
        if (context.Items.TryGetValue(ItemKey, out var kept) && kept is ClaimsPrincipal principal) return principal;

        var rebuilt = await TransportedClaims.RebuildAsync(context.User, services);
        context.Items[ItemKey] = rebuilt;
        return rebuilt;
    }
}
