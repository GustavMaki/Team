using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Tharga.Team.Blazor.Features.Simulation;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// Server-side claims transformation that reads the selected_team_id cookie
/// and enriches the principal with team, role, access level, and scope claims.
/// Registered automatically by AddThargaTeamBlazor — works for Server, SSR, and hybrid apps.
/// </summary>
/// <remarks>
/// The claims themselves are issued by <see cref="TeamClaimsIssuer"/>, which the circuit's rebuild of a transported
/// principal uses too (Tharga/Team#595). This type adds what only an HTTP request has: the host's enricher, the cookies,
/// and the re-entrance guard.
/// </remarks>
internal class TeamServerClaimsTransformation : IClaimsTransformation
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly TeamClaimsIssuer _issuer;
    private readonly ITeamClaimsEnricher _claimsEnricher;

    public TeamServerClaimsTransformation(
        IHttpContextAccessor httpContextAccessor,
        TeamMembershipClaimsBuilder membershipClaimsBuilder,
        ISystemRoleRegistry systemRoleRegistry = null,
        ITeamClaimsEnricher claimsEnricher = null)
    {
        _httpContextAccessor = httpContextAccessor;
        _issuer = new TeamClaimsIssuer(membershipClaimsBuilder, systemRoleRegistry);
        _claimsEnricher = claimsEnricher;
    }

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
            return principal;

        // Re-entrance guard: if team claims are already present, skip
        if (identity.HasClaim(c => c.Type == Constants.TeamKeyCookie))
            return principal;

        // Run custom claims enricher before member lookup and consent evaluation
        if (_claimsEnricher != null)
        {
            await _claimsEnricher.EnrichAsync(identity);
        }

        // Added as SystemScope claims so [RequireScope] works the same as for team scopes, applied even with no team selected.
        _issuer.AddSystemScopes(identity);

        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext == null)
            return principal;

        if (!httpContext.Request.Cookies.TryGetValue(Constants.SelectedTeamKeyCookie, out var teamKey)
            || string.IsNullOrEmpty(teamKey))
            return principal;

        httpContext.Request.Cookies.TryGetValue(AccessSimulationCookie.Name, out var simulation);

        await _issuer.AddTeamAsync(principal, identity, teamKey, simulation);

        return principal;
    }
}
