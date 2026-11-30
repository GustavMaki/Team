using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Tharga.Team.Blazor.Features.Simulation;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// Issues the derived claims again for a user that came through <see cref="TeamClaims.ForTransport"/> (Tharga/Team#595).
/// </summary>
/// <remarks>
/// <b>The same issuance an HTTP request runs</b> (<see cref="TeamClaimsIssuer"/>), from the inputs the user carries: the app
/// roles, the selected team, the simulation. The roles a simulation removed are put back first, as every path that issues
/// claims again does, so consent resolves; the simulation then removes them again. The host's enricher is not run: it ran on
/// the request the user was transported from, and its claims came along.
/// <para>
/// <b>Stateless.</b> It reads the user and the store, nothing held in memory, so the instance that answered the negotiate
/// request and the one hosting the connection need share nothing. It records no activity, since the request the user came
/// from already did.
/// </para>
/// </remarks>
internal static class TransportedClaims
{
    /// <summary>The message for a transported user that reached authorization without its claims issued again.</summary>
    public const string NotRebuiltMessage =
        "The signed-in user came through TeamClaims.ForTransport and their team claims were never issued again, so every scope " +
        "check would refuse them. AddThargaTeamBlazor issues them again in the Blazor Server authentication state provider it " +
        "registers; a host that registers its own AuthenticationStateProvider cannot use TeamClaims.ForTransport. A hub reads its " +
        "caller through ITeamHubUser.";

    /// <summary><paramref name="user"/> with its derived claims issued again, or <paramref name="user"/> itself when it was not transported.</summary>
    public static async Task<ClaimsPrincipal> RebuildAsync(ClaimsPrincipal user, IServiceProvider services)
    {
        if (!TeamClaims.IsTransported(user)) return user;

        var source = (ClaimsIdentity)AccessSimulationFilter.RestoreRemovedRoles(user).Identity!;
        var identity = new ClaimsIdentity(
            source.Claims.Where(c => c.Type != TeamClaims.TransportedClaimType),
            source.AuthenticationType,
            source.NameClaimType,
            source.RoleClaimType);
        var principal = new ClaimsPrincipal(identity);

        var issuer = new TeamClaimsIssuer(services.GetRequiredService<TeamMembershipClaimsBuilder>(), services.GetService<ISystemRoleRegistry>());
        issuer.AddSystemScopes(identity);
        await issuer.AddTeamAsync(
            principal,
            identity,
            identity.FindFirst(Constants.TeamKeyCookie)?.Value,
            identity.FindFirst(AccessSimulationCookie.ClaimType)?.Value,
            recordActivity: false);

        return principal;
    }

    /// <summary>
    /// The state a circuit is handed, with a transported user issued its claims again in a fresh scope before anything reads
    /// it. Any other state is passed on as it is.
    /// </summary>
    /// <remarks>
    /// A fresh scope, as the revalidator uses, so the rebuild shares no scoped service with a render in flight and does not
    /// resolve the circuit's own authentication state provider while it is being seeded.
    /// </remarks>
    public static Task<AuthenticationState> WhenRebuilt(Task<AuthenticationState> state, IServiceScopeFactory scopeFactory)
    {
        if (state.IsCompletedSuccessfully && !TeamClaims.IsTransported(state.Result.User)) return state;

        return RebuildStateAsync(state, scopeFactory);
    }

    private static async Task<AuthenticationState> RebuildStateAsync(Task<AuthenticationState> state, IServiceScopeFactory scopeFactory)
    {
        var current = await state;
        if (!TeamClaims.IsTransported(current.User)) return current;

        await using var scope = scopeFactory.CreateAsyncScope();
        return new AuthenticationState(await RebuildAsync(current.User, scope.ServiceProvider));
    }
}
