using System.Security.Claims;
using Tharga.Team.Blazor.Features.Simulation;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// Issues the claims the toolkit derives for a caller: the system scopes their app roles grant, and for a selected team
/// the membership or consent claims and any access simulation in force there.
/// </summary>
/// <remarks>
/// <b>One copy, read by every boundary that issues claims.</b> <see cref="TeamServerClaimsTransformation"/> calls it on an
/// HTTP request with the cookies' values; the circuit's rebuild of a principal that came through
/// <see cref="TeamClaims.ForTransport"/> calls it with the values the principal carries (Tharga/Team#595). The host's
/// <see cref="ITeamClaimsEnricher"/> and the transformation's re-entrance guard stay outside: the enricher's claims travel
/// with the principal, and the guard keys on <c>team_id</c>, which a transported principal still carries.
/// </remarks>
internal sealed class TeamClaimsIssuer
{
    private readonly TeamMembershipClaimsBuilder _membershipClaimsBuilder;
    private readonly ISystemRoleRegistry _systemRoleRegistry;

    public TeamClaimsIssuer(TeamMembershipClaimsBuilder membershipClaimsBuilder, ISystemRoleRegistry systemRoleRegistry = null)
    {
        _membershipClaimsBuilder = membershipClaimsBuilder;
        _systemRoleRegistry = systemRoleRegistry;
    }

    /// <summary>
    /// System scopes: global capabilities granted by the caller's app roles, team-independent and so added whether or not
    /// a team is selected.
    /// </summary>
    public void AddSystemScopes(ClaimsIdentity identity)
    {
        if (_systemRoleRegistry == null) return;

        var appRoles = identity.Claims.Where(c => c.Type == ClaimTypes.Role).Select(c => c.Value).ToArray();
        foreach (var scope in _systemRoleRegistry.GetScopesForRoles(appRoles))
            AddClaimSafe(identity, TeamClaimTypes.SystemScope, scope);
    }

    /// <summary>
    /// Marks <paramref name="teamKey"/> as selected, adds the membership or consent claims for it, and applies the
    /// simulation <paramref name="simulationValue"/> names when it was started in that team.
    /// </summary>
    /// <param name="principal">The caller, whose identity is <paramref name="identity"/>.</param>
    /// <param name="identity">The identity the claims are added to.</param>
    /// <param name="teamKey">The selected team.</param>
    /// <param name="simulationValue">The raw <c>access_simulation</c> value, or null.</param>
    /// <param name="recordActivity">Whether resolving the caller counts as them being active.</param>
    /// <remarks>
    /// <b>The simulation is applied last</b>, after everything else has been added: the point is to remove from the
    /// complete set, and a filter applied earlier would be undone by whatever was issued after it. Its raw value is stamped
    /// onto the identity so the in-circuit revalidator can apply it again without an <c>HttpContext</c>. Only a simulation
    /// started in <paramref name="teamKey"/> is applied or stamped (Tharga/Team#276), and it names its target rather than
    /// its scopes, so it is resolved first (Tharga/Team#596).
    /// </remarks>
    public async Task AddTeamAsync(ClaimsPrincipal principal, ClaimsIdentity identity, string teamKey, string simulationValue, bool recordActivity = true)
    {
        if (string.IsNullOrEmpty(teamKey)) return;

        AddClaimSafe(identity, Constants.TeamKeyCookie, teamKey);

        foreach (var claim in await _membershipClaimsBuilder.BuildAsync(principal, teamKey, recordActivity))
            AddClaimSafe(identity, claim.Type, claim.Value);

        if (string.IsNullOrEmpty(simulationValue)) return;

        var simulation = AccessSimulationCookie.ReadForTeam(simulationValue, teamKey);
        if (simulation == null) return;

        AddClaimSafe(identity, AccessSimulationCookie.ClaimType, simulationValue);
        AccessSimulationFilter.Apply(new ClaimsPrincipal(identity), await _membershipClaimsBuilder.ResolveSimulationAsync(simulation, teamKey));
    }

    private static void AddClaimSafe(ClaimsIdentity identity, string type, string value)
    {
        if (!identity.HasClaim(c => c.Type == type && c.Value == value))
            identity.AddClaim(new Claim(type, value));
    }
}
