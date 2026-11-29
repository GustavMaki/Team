using System.Security.Claims;
using Tharga.Team;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// Which of a caller's claims were issued for their selected team, as opposed to what they signed in with or hold across the system.
/// </summary>
/// <remarks>
/// <b>One classification, read by both paths that take team claims off a principal:</b> <see cref="TeamClaimRevalidator"/>, which rebuilds them
/// for the same team, and <see cref="TeamGrantService"/>, which asks about another team and must not let one team's roles count as consent in the
/// next. Two copies could disagree about what is team-derived, and the claim one of them missed would be the one carried across.
/// </remarks>
internal static class TeamDerivedClaims
{
    /// <summary>
    /// A claim issued by team enrichment: the team key, access level, member key, a team role (<see cref="Roles.TeamMember"/> or
    /// <c>Team{AccessLevel}</c>), or a team scope. A scope claim whose value is one of <paramref name="systemScopes"/> is not: those are
    /// team-independent.
    /// </summary>
    public static bool IsTeamDerived(Claim claim, IReadOnlySet<string> systemScopes)
    {
        if (claim.Type is TeamClaimTypes.TeamKey or TeamClaimTypes.AccessLevel or TeamClaimTypes.MemberKey)
            return true;
        if (claim.Type == TeamClaimTypes.Scope)
            return !systemScopes.Contains(claim.Value);
        if (claim.Type == ClaimTypes.Role)
            return TeamRoleNames.IsTeamDerived(claim.Value);
        return false;
    }

    /// <summary>
    /// The system scopes <paramref name="principal"/>'s app roles grant, computed from those roles alone, without the team roles enrichment added,
    /// as the claims transformation does before any team role is present.
    /// </summary>
    public static IReadOnlySet<string> SystemScopesOf(ClaimsPrincipal principal, ISystemRoleRegistry systemRoleRegistry)
    {
        var appRoles = principal.Claims
            .Where(c => c.Type == ClaimTypes.Role && !TeamRoleNames.IsTeamDerived(c.Value))
            .Select(c => c.Value)
            .ToArray();

        return systemRoleRegistry?.GetScopesForRoles(appRoles)?.ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
    }
}
