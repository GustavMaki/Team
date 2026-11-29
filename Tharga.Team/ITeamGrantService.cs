using System.Security.Claims;

namespace Tharga.Team;

/// <summary>
/// Whether a caller holds a team scope in a given team, <b>including a team other than the one their claims were issued for</b>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it exists.</b> A request carries team claims for one team only: the one the <c>selected_team_id</c> cookie names. Every tab of a browser
/// shares that cookie, so with two tabs on two teams it names whichever switched last, and a check against the request's claims refuses the other
/// tab's own team. A SignalR hub authorising a join is the usual case: the tab still on the other team is refused on every load and reconnect,
/// although its user may use that team (Tharga/Team#567).
/// </para>
/// <para>
/// <b>The same rules the claims are issued by, not a copy of them.</b> For the team the caller's claims were issued for, the answer is read from
/// those claims, exactly as <c>TeamScopeGate.HasTeamScope</c> reads it, so an access simulation in force there is honoured. For any other team it
/// is decided the way the claims for that team would be: membership, suspension, the team's consent and the host's <see cref="ITeamEntryGuard"/>.
/// The claims issued for the selected team are left out of that decision, so a role such as <c>TeamAdministrator</c> earned in one team never
/// counts as a consented role in another. A simulation applies only in the team it was started in, so another team is answered from the caller's
/// real access.
/// </para>
/// <para>
/// <b>Fails closed.</b> An unauthenticated caller, an empty scope or team, and an API key asked about any team but its own hold nothing: a key is
/// bound to the team it was issued for. System scopes do not satisfy it either; check those with <c>TeamScopeGate.HasSystemScope</c>.
/// </para>
/// <para>
/// <b>It grants nothing.</b> It answers a question about the principal it is given; acting on the answer is the caller's decision. Asking does not
/// count as the user being active. Nothing is cached here beyond the entry guard's own short cache, so a hub that asks on every message rather than
/// once per join can cache the answer per connection.
/// </para>
/// Registered by <c>AddThargaTeamBlazor</c>; a host that registers its own first keeps it.
/// </remarks>
/// <example>
/// <code>
/// public class TeamHub(ITeamGrantService grants) : Hub
/// {
///     public async Task JoinTeamAsync(string teamKey)
///     {
///         if (!await grants.HasTeamScopeAsync(Context.User, TeamScopes.Read, teamKey, Context.ConnectionAborted))
///             throw new HubException("Not allowed.");
///
///         await Groups.AddToGroupAsync(Context.ConnectionId, teamKey);
///     }
/// }
/// </code>
/// </example>
public interface ITeamGrantService
{
    /// <summary>Whether <paramref name="caller"/> holds the team scope <paramref name="scope"/> in <paramref name="teamKey"/>.</summary>
    /// <param name="caller">The principal to answer for, such as a hub's <c>Context.User</c>.</param>
    /// <param name="scope">The team scope, such as <c>team:read</c>.</param>
    /// <param name="teamKey">The team, which need not be the one the caller has selected.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    Task<bool> HasTeamScopeAsync(ClaimsPrincipal caller, string scope, string teamKey, CancellationToken cancellationToken = default);
}
