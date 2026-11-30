using Tharga.Team;

namespace Tharga.Team.Blazor.Features.Simulation;

/// <summary>
/// Turns a simulation's target (its access level, roles and named scopes) into the scope set it stands for, and back
/// into the smallest form that names the same target.
/// </summary>
/// <remarks>
/// <b>The cookie carries the target, never its resolved scopes</b> (Tharga/Team#596). A resolved set grows with how
/// far a role expands, and once stamped onto the principal as a claim it was copied into every transport token, so a
/// demo by a caller with a large role pushed an Azure SignalR access token past its 4 KB limit.
/// <para>
/// <b>Resolved through <see cref="TeamGrantResolver.ResolveScopesAsync(string, AccessLevel?, IEnumerable{string}, IEnumerable{string})"/></b>,
/// the composition a member's own claims are issued from, so a simulated target carries what a member holding it
/// would. With no level the target composes as <see cref="AccessLevel.Custom"/>: its roles and named scopes, nothing
/// from a level. The named scopes are kept in the result regardless, so a host with no scope registry keeps what it
/// named.
/// </para>
/// <para>
/// Untrusted throughout, like the cookie. A target that names a role or level the caller does not hold resolves to
/// scopes the filter then intersects with the caller's own, so naming more can never show more.
/// </para>
/// </remarks>
internal sealed class AccessSimulationResolver
{
    private readonly TeamGrantResolver _grants;

    public AccessSimulationResolver(TeamGrantResolver grants)
    {
        _grants = grants;
    }

    /// <summary>
    /// <paramref name="simulation"/> with <see cref="AccessSimulation.Scopes"/> holding the target's full scope set in
    /// <paramref name="teamKey"/>. A demo, which keeps every team scope, is returned as it is.
    /// </summary>
    /// <remarks>
    /// Idempotent: a simulation whose scopes are already the full set resolves to the same set. That is what lets a
    /// cookie written before targets were stored, which carried the full list, keep working unchanged.
    /// </remarks>
    public async Task<AccessSimulation> ResolveAsync(AccessSimulation simulation, string teamKey)
    {
        if (simulation == null || simulation.Kind == AccessSimulationKind.Demo) return simulation;

        var named = simulation.Scopes ?? [];
        var composed = await ComposeAsync(teamKey, simulation, named);

        return simulation with { Scopes = [.. composed.Union(named, StringComparer.Ordinal)] };
    }

    /// <summary>
    /// <paramref name="simulation"/> reduced to what the cookie needs: the scopes it names beyond what its level and
    /// roles grant in <paramref name="teamKey"/>. A demo keeps no scopes and no roles.
    /// </summary>
    public async Task<AccessSimulation> CompactAsync(AccessSimulation simulation, string teamKey)
    {
        if (simulation == null) return null;
        if (simulation.Kind == AccessSimulationKind.Demo) return simulation with { Scopes = [], Roles = [] };

        var inherited = (await ComposeAsync(teamKey, simulation, [])).ToHashSet(StringComparer.Ordinal);

        return simulation with
        {
            Scopes = [.. (simulation.Scopes ?? []).Where(s => !inherited.Contains(s)).Distinct(StringComparer.Ordinal)]
        };
    }

    private Task<IReadOnlyList<string>> ComposeAsync(string teamKey, AccessSimulation simulation, IEnumerable<string> named)
        => _grants.ResolveScopesAsync(teamKey, simulation.AccessLevel ?? AccessLevel.Custom, simulation.Roles ?? [], named);
}
