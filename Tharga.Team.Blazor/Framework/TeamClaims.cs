using System.Security.Claims;
using Tharga.Team.Blazor.Features.Simulation;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// The claims of a signed-in user worth sending through a transport that copies them, such as the access token Azure
/// SignalR Service issues to each client.
/// </summary>
/// <remarks>
/// <b>Use it with Azure SignalR Service in front of a Blazor Server host</b> (Tharga/Team#595):
/// <code>
/// builder.Services.AddSignalR().AddAzureSignalR(o => o.ClaimsProvider = context => TeamClaims.ForTransport(context.User));
/// </code>
/// The service copies every claim of the negotiating user into a client access token it refuses past 4 KB, and the app
/// server rebuilds the user of each connection, the Blazor circuit's included, from that token alone: no cookie, and no
/// claims transformation. The toolkit issues one claim per team scope and per system scope, so a user with many scopes
/// could not connect at all.
/// <para>
/// <b>What is sent</b> is what the user signed in with (their identity and app roles, and what the host's
/// <see cref="ITeamClaimsEnricher"/> added), the selected team, the session, and the access simulation in force. What is
/// left out is everything the toolkit derives from those: team scopes, system scopes, the access level, the member key and
/// the team roles. They are issued again on the server when the connection opens, through the code an HTTP request uses,
/// so the size of the token no longer depends on how many scopes the user holds.
/// </para>
/// <para>
/// The circuit rebuilds them on its own. A host hub reads its caller through <see cref="ITeamHubUser"/>, because a hub
/// connection's user cannot be replaced once it has connected.
/// </para>
/// </remarks>
public static class TeamClaims
{
    /// <summary>Claim type marking a user whose derived claims were left out for transport, and must be issued again.</summary>
    internal const string TransportedClaimType = "tharga_transported";

    /// <summary>The value of <see cref="TransportedClaimType"/>.</summary>
    internal const string TransportedClaimValue = "identity";

    /// <summary>
    /// <paramref name="user"/>'s claims without the ones the toolkit derives, and a marker saying so. An anonymous user's
    /// claims are returned as they are.
    /// </summary>
    public static IEnumerable<Claim> ForTransport(ClaimsPrincipal user)
    {
        if (user?.Identity?.IsAuthenticated != true) return user?.Claims ?? [];

        return
        [
            .. user.Claims.Where(c => !IsDerived(c) && c.Type != TransportedClaimType),
            new Claim(TransportedClaimType, TransportedClaimValue)
        ];
    }

    /// <summary>Whether <paramref name="principal"/> came through <see cref="ForTransport"/> and has not been issued its claims again.</summary>
    internal static bool IsTransported(ClaimsPrincipal principal)
        => principal?.HasClaim(TransportedClaimType, TransportedClaimValue) == true;

    /// <summary>
    /// A claim the toolkit derives, and so issues again rather than carries: a team scope, a system scope, or anything
    /// <see cref="TeamDerivedClaims.IsTeamDerived"/> counts as issued for the selected team.
    /// </summary>
    /// <remarks>
    /// The selection itself (<c>team_id</c>), the simulation and the record of an app role the simulation removed are
    /// inputs, and are carried.
    /// </remarks>
    private static bool IsDerived(Claim claim)
        => claim.Type is TeamClaimTypes.Scope or TeamClaimTypes.SystemScope
           || TeamDerivedClaims.IsTeamDerived(claim, NoSystemScopes);

    private static readonly IReadOnlySet<string> NoSystemScopes = new HashSet<string>();
}
