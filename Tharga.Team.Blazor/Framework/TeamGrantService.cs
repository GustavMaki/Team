using System.Security.Claims;
using Tharga.Team;
using Tharga.Team.Blazor.Features.Simulation;
using Tharga.Team.Service;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// <see cref="ITeamGrantService"/> over the claims path itself: the issued claims for the caller's own team, and
/// <see cref="TeamMembershipClaimsBuilder"/>, the builder the claims transformation and the circuit's revalidation use, for any other.
/// </summary>
/// <remarks>
/// Adds no rule of its own. Membership, suspension, consent and the entry guard are decided by the builder, so this cannot answer differently
/// from the claims a request for that team would be given.
/// </remarks>
internal sealed class TeamGrantService(TeamMembershipClaimsBuilder builder, ISystemRoleRegistry systemRoleRegistry = null) : ITeamGrantService
{
    public async Task<bool> HasTeamScopeAsync(ClaimsPrincipal caller, string scope, string teamKey, CancellationToken cancellationToken = default)
    {
        if (caller?.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(scope) || string.IsNullOrEmpty(teamKey)) return false;

        if (caller.FindFirst(TeamClaimTypes.TeamKey)?.Value == teamKey) return TeamScopePolicy.HasTeamScope(caller, scope, teamKey);

        // A key is bound to the team it was issued for, and the builder resolves people, not keys.
        if (caller.HasClaim(c => c.Type == TeamClaimTypes.ApiKeyId)) return false;

        var claims = await builder.BuildAsync(WithoutSelectedTeam(caller), teamKey, recordActivity: false, cancellationToken);
        return claims.Any(c => c.Type == TeamClaimTypes.Scope && c.Value == scope);
    }

    /// <summary>
    /// <paramref name="caller"/> as they signed in, without what was issued for the team they have selected: those claims say nothing about another
    /// team, and a team role among them would otherwise match that team's consent.
    /// </summary>
    /// <remarks>
    /// The app roles a simulation removed are put back first. A simulation applies to the team it was started in only, and consent to another team is
    /// resolved from those roles.
    /// </remarks>
    private ClaimsPrincipal WithoutSelectedTeam(ClaimsPrincipal caller)
    {
        caller = AccessSimulationFilter.RestoreRemovedRoles(caller);
        var systemScopes = TeamDerivedClaims.SystemScopesOf(caller, systemRoleRegistry);

        return new ClaimsPrincipal(caller.Identities.Select(identity => new ClaimsIdentity(
            identity.Claims.Where(c => !TeamDerivedClaims.IsTeamDerived(c, systemScopes) && !IsSelectionMarker(c)),
            identity.AuthenticationType,
            identity.NameClaimType,
            identity.RoleClaimType)));
    }

    private static bool IsSelectionMarker(Claim claim) => claim.Type is Constants.TeamKeyCookie or AccessSimulationCookie.ClaimType;
}
