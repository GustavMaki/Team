using System.Security.Claims;
using Microsoft.Extensions.Options;
using Tharga.Team;
using Tharga.Team.Blazor.Features.Simulation;
using Tharga.Team.Service;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// Computes the team-membership/consent claims for a caller in a given team: team key, the
/// <see cref="Roles.TeamMember"/> and <c>Team{AccessLevel}</c> roles, access level, member key, and the
/// effective team scopes. Shared by <see cref="TeamServerClaimsTransformation"/> (initial HTTP
/// enrichment) and <see cref="TeamClaimRevalidator"/> (periodic in-circuit revalidation) so the two
/// server paths cannot drift.
/// </summary>
/// <remarks>
/// Returns only the team-derived claims — not the team-independent system scopes (those come from the
/// caller's app roles and are added separately by the transformation). Returns an empty list when the
/// caller has no membership and no consent access to the team.
/// </remarks>
internal sealed class TeamMembershipClaimsBuilder
{
    private readonly IUserService _userService;
    private readonly ThargaBlazorOptions _options;
    private readonly TeamGrantResolver _resolver;
    private readonly TeamEntryEvaluator _entry;

    public TeamMembershipClaimsBuilder(
        ITeamService teamService,
        IUserService userService,
        IOptions<ThargaBlazorOptions> options,
        IScopeRegistry scopeRegistry = null,
        ITenantRoleService tenantRoleService = null,
        TeamEntryEvaluator entry = null)
    {
        _userService = userService;
        _options = options.Value;
        _resolver = new TeamGrantResolver(teamService, scopeRegistry, tenantRoleService);
        _entry = entry;
    }

    /// <param name="principal">The caller.</param>
    /// <param name="teamKey">The team to build the claims for.</param>
    /// <param name="recordActivity">
    /// Whether resolving the caller counts as them being active. True for a request; false for the periodic
    /// revalidation, which runs for an idle tab too.
    /// </param>
    /// <param name="cancellationToken">Cancels the entry guard's check.</param>
    public async Task<IReadOnlyList<Claim>> BuildAsync(ClaimsPrincipal principal, string teamKey, bool recordActivity = true, CancellationToken cancellationToken = default)
    {
        var claims = new List<Claim>();
        if (string.IsNullOrEmpty(teamKey))
            return claims;

        var user = recordActivity
            ? await _userService.GetCurrentUserAsync(principal)
            : await _userService.GetCurrentUserAsync(principal, recordActivity: false);

        // Membership, suspension and consent are all decided by TeamGrantResolver, which the MCP surface
        // reads too. This method's job is only to express the answer as claims — two copies of the rule
        // is exactly how the team:read hole came about.
        var grant = await _resolver.ResolveAsync(principal, user?.Key, teamKey, _options.Consent.AccessLevel);

        // Null covers "not a member", "suspended", and "no consented role" alike, and no TeamKey claim is
        // issued for any of them: with one, service-layer checks would treat the caller as being in the
        // team regardless of holding no scopes there.
        if (grant == null)
            return claims;

        // The host's rule for who may work in this team now, asked only of someone who is allowed in at all. Enforced here, where the claims are built, so
        // the HTTP request, the circuit's revalidation and a team switch all agree, and a team picked by setting the cookie by hand is refused as well: a
        // refused team is not issued, so the caller has no team selected rather than one they may not use. With no guard registered this is skipped.
        if (_entry is { Active: true } && !(await _entry.EvaluateAsync(principal, user?.Key, teamKey, cancellationToken)).Allowed)
            return claims;

        claims.Add(new Claim(TeamClaimTypes.TeamKey, teamKey));
        claims.Add(new Claim(ClaimTypes.Role, Roles.TeamMember));
        claims.Add(new Claim(ClaimTypes.Role, $"Team{grant.AccessLevel}"));
        claims.Add(new Claim(TeamClaimTypes.AccessLevel, grant.AccessLevel.ToString()));

        if (!string.IsNullOrEmpty(grant.MemberKey))
            claims.Add(new Claim(TeamClaimTypes.MemberKey, grant.MemberKey));

        foreach (var scope in grant.Scopes)
            claims.Add(new Claim(TeamClaimTypes.Scope, scope));

        return claims;
    }

    /// <summary>
    /// The full target of <paramref name="simulation"/> in <paramref name="teamKey"/>, resolved through the same
    /// composition as the caller's own grant (Tharga/Team#596). Null stays null.
    /// </summary>
    /// <remarks>
    /// Here, beside the grant, so the HTTP transformation and the circuit's revalidation resolve a simulation exactly as
    /// they resolve the caller, and cannot disagree about what it keeps.
    /// </remarks>
    public Task<AccessSimulation> ResolveSimulationAsync(AccessSimulation simulation, string teamKey)
        => new AccessSimulationResolver(_resolver).ResolveAsync(simulation, teamKey);
}
