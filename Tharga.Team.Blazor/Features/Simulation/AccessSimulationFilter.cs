using System.Security.Claims;
using Tharga.Team;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Features.Simulation;

/// <summary>
/// Narrows an already-issued principal to the access being simulated.
/// </summary>
/// <remarks>
/// <b>Scopes are strictly subtractive. There is no code path here that adds a scope claim</b> — team or
/// system. That is what makes de-escalation a property of this type rather than of a calculation being
/// right: a bug can only remove too much, which the caller sees immediately and reverses. It is also why
/// the simulation may travel in a cookie the caller can edit — forging one can only take more away. The one
/// other claim it adds, <see cref="RemovedRoleClaimType"/>, records a removed app role and authorizes nothing.
/// <para>
/// <b>The access level is the one exception, and it is a clamped replacement rather than a removal.</b>
/// It is a single value that <c>[RequireAccessLevel]</c> reads directly, and the matching
/// <c>Team{Level}</c> role is what <c>AuthorizeView Roles="…"</c> matches, so a simulation that only
/// removed them would show a caller with no level at all rather than a lower one. Both move together,
/// through <see cref="AccessLevelPrivilege.Clamp(AccessLevel, AccessLevel)"/>, so they cannot disagree and neither can rise.
/// </para>
/// <para>
/// Identity claims — name, subject, email, <see cref="TeamClaimTypes.MemberKey"/>,
/// <see cref="TeamClaimTypes.TeamKey"/> — are never touched. The audit actor therefore stays the real
/// caller by construction, not by a rule someone has to remember to apply.
/// </para>
/// <para>
/// <b>Every identity on the principal is filtered, not just the primary one.</b> Authorization reads
/// <c>ClaimsPrincipal.Claims</c>, which is the union across identities, so a scope left on a secondary
/// identity would still be honoured — the simulation would appear to work while granting the scope it
/// claimed to remove.
/// </para>
/// </remarks>
internal static class AccessSimulationFilter
{
    /// <summary>
    /// Applies <paramref name="simulation"/> to <paramref name="principal"/> in place. A null simulation
    /// leaves it untouched.
    /// </summary>
    public static void Apply(ClaimsPrincipal principal, AccessSimulation simulation)
    {
        if (principal == null || simulation == null) return;

        foreach (var identity in principal.Identities)
        {
            ApplyTo(identity, simulation);
        }
    }

    /// <remarks>
    /// <b>A demo keeps every team scope</b> and carries none to compare against (Tharga/Team#596): its target is the
    /// caller's own team access, so listing it only made the cookie grow with that access. Any other kind is expected
    /// resolved (<see cref="AccessSimulationResolver.ResolveAsync"/>); an unresolved one can only remove too much.
    /// </remarks>
    private static void ApplyTo(ClaimsIdentity identity, AccessSimulation simulation)
    {
        if (simulation.Kind != AccessSimulationKind.Demo)
        {
            var kept = new HashSet<string>(simulation.Scopes ?? [], StringComparer.OrdinalIgnoreCase);
            RemoveWhere(identity, c => c.Type == TeamClaimTypes.Scope && !kept.Contains(c.Value));
        }

        if (simulation.DropSystemScopes)
            RemoveWhere(identity, c => c.Type == TeamClaimTypes.SystemScope);

        if (simulation.DropAppRoles)
            RemoveAppRoles(identity);

        ApplyAccessLevel(identity, simulation.AccessLevel);
    }

    /// <summary>
    /// Claim type recording an app role this filter removed, so claims can be issued again from what the caller really
    /// holds.
    /// </summary>
    /// <remarks>
    /// <b>Consent is resolved from app roles</b>, and every simulation drops them, so a path that issues team claims again
    /// from the simulated principal (the circuit's revalidation, the rebuild of a transported principal, a check against
    /// another team) found no role and so no consent: a caller who reaches the team only through consent lost it while
    /// simulating. Recorded under a type of its own, which <c>IsInRole</c>, <c>AuthorizeView Roles</c> and role policies
    /// never read, so it grants nothing where it is. It is turned back into a role only by
    /// <see cref="RestoreRemovedRoles"/>, ahead of issuing claims that this filter then narrows again.
    /// </remarks>
    internal const string RemovedRoleClaimType = "tharga_simulation_removed_role";

    /// <summary>
    /// <paramref name="principal"/> with the app roles a simulation removed put back, for issuing its claims again. The
    /// same instance when nothing was removed.
    /// </summary>
    /// <remarks>
    /// <b>Never authorize on the result.</b> It is the caller before the simulation, the input to claims issuance, which
    /// applies the simulation to what it issues.
    /// </remarks>
    public static ClaimsPrincipal RestoreRemovedRoles(ClaimsPrincipal principal)
    {
        if (principal == null || !principal.HasClaim(c => c.Type == RemovedRoleClaimType)) return principal;

        return new ClaimsPrincipal(principal.Identities.Select(identity => new ClaimsIdentity(
            identity.Claims
                .Select(c => c.Type == RemovedRoleClaimType ? new Claim(ClaimTypes.Role, c.Value) : c)
                .DistinctBy(c => (c.Type, c.Value)),
            identity.AuthenticationType,
            identity.NameClaimType,
            identity.RoleClaimType)));
    }

    private static void RemoveAppRoles(ClaimsIdentity identity)
    {
        foreach (var role in identity.Claims.Where(c => c.Type == ClaimTypes.Role && !IsTeamRole(c.Value)).ToArray())
        {
            RemoveWhere(identity, c => ReferenceEquals(c, role));
            if (!identity.HasClaim(RemovedRoleClaimType, role.Value))
                identity.AddClaim(new Claim(RemovedRoleClaimType, role.Value));
        }
    }

    /// <remarks>
    /// The only place a claim is added, and it can only ever replace a level with a less privileged one.
    /// If the requested level is an escalation, <see cref="AccessLevelPrivilege.Clamp(AccessLevel, AccessLevel)"/> returns the real
    /// level and nothing changes.
    /// </remarks>
    private static void ApplyAccessLevel(ClaimsIdentity identity, AccessLevel? requested)
    {
        if (requested == null) return;

        var current = identity.FindFirst(TeamClaimTypes.AccessLevel)?.Value;
        if (!Enum.TryParse<AccessLevel>(current, out var actual)) return;

        var effective = AccessLevelPrivilege.Clamp(requested.Value, actual);
        if (effective == actual) return;

        RemoveWhere(identity, c => c.Type == TeamClaimTypes.AccessLevel);
        RemoveWhere(identity, c => c.Type == ClaimTypes.Role && IsAccessLevelRole(c.Value));

        identity.AddClaim(new Claim(TeamClaimTypes.AccessLevel, effective.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Role, $"Team{effective}"));
    }

    /// <summary>
    /// Roles the toolkit derives from team membership, as opposed to the app roles an identity provider
    /// issued. Team roles follow the simulated access level; app roles are the caller's own.
    /// </summary>
    // Qualified: there is a Features.Roles namespace, so a bare `Roles` binds to it rather than to the
    // Framework class.
    private static bool IsTeamRole(string role)
        => role == Framework.Roles.TeamMember || IsAccessLevelRole(role);

    private static bool IsAccessLevelRole(string role)
        => Enum.GetNames<AccessLevel>().Any(level => role == $"Team{level}");

    /// <remarks>
    /// <see cref="ClaimsIdentity.TryRemoveClaim"/> refuses a claim it does not own. Every claim reached
    /// here comes from <c>identity.Claims</c>, so it is owned — but the return value is checked anyway,
    /// because a silently surviving scope claim is the one failure this type exists to prevent.
    /// </remarks>
    private static void RemoveWhere(ClaimsIdentity identity, Func<Claim, bool> predicate)
    {
        foreach (var claim in identity.Claims.Where(predicate).ToArray())
        {
            if (!identity.TryRemoveClaim(claim))
            {
                throw new InvalidOperationException(
                    $"Access simulation could not remove the claim '{claim.Type}'. Refusing to continue: " +
                    "a simulation that silently keeps a claim it reported removing would show more access than it states.");
            }
        }
    }
}
