using System.Security.Claims;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Tharga.Team.Blazor.Features.Authentication;
using Tharga.Team.Blazor.Features.Simulation;
using Tharga.Team.Blazor.Framework;
using Tharga.Team;

namespace Tharga.Team.Blazor.Features.Team;

/// <summary>
/// Which team the caller currently has selected, and the set they may choose from.
/// </summary>
/// <remarks>
/// <b>Filtered, not gated — deliberately, and the reason has to be written down because it injects the
/// unchecked <see cref="ITeamService"/>.</b> This is a first-level read (a person opening the selector) that
/// names no team, so there is nothing for <c>[RequireScope]</c> to check against: the whole question is
/// <i>which</i> teams the caller may see. It answers by recomputing visibility per item —
/// <see cref="GetVisibleTeamsAsync"/> widens to every team only for a caller holding
/// <c>SystemTeamScopes.Read</c> and otherwise returns their own memberships — which is the "Filtered" row of
/// the service-classification table.
/// <para>
/// Selecting a team carries no access on its own. A non-member gets scopes only where the team has consented
/// to a role they hold, and that is decided by <c>TeamGrantResolver</c> when claims are built, not here.
/// </para>
/// <para>
/// Because it is not a component, the component guard does not cover it; <c>InternalServiceHolderGuardTests</c>
/// does, and pins the <see cref="ITeamService"/> members it may call, so a new call fails until it is written
/// down there. <b>Do not follow this as a pattern</b> — a new surface reaching for <see cref="ITeamService"/>
/// almost certainly wants a gated facet instead.
/// </para>
/// <para>
/// <b>Going to another page while the selection waits for a step-up sends the browser to do it</b> (Tharga/Team#602,
/// <see cref="TeamEntryOptions.StepUpOnNavigation"/>). Navigation is the one thing every attempt to work in the team has in common, whatever the host's
/// pages are, and it is a moment the caller chose, so nobody is sent away from a page they are reading. Only a change of path counts, and not to the
/// library's own pages that need no team (<see cref="TeamEntryNavigation"/>). Choosing another team in the selector does not navigate, so the caller's
/// other teams stay reachable. It follows the selection only: a check of <see cref="ITeamEntryService"/> made for any other reason sends nobody anywhere.
/// </para>
/// </remarks>
internal class TeamStateService : ITeamStateService, IDisposable
{
    private readonly ITeamService _teamService;
    private readonly NavigationManager _navigationManager;
    private readonly ILocalStorageService _localStorageService;
    private readonly IJSRuntime _jSRuntime;
    private readonly AuthenticationStateProvider _authenticationStateProvider;
    private readonly ThargaBlazorOptions _options;
    private readonly ILogger<TeamStateService> _logger;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly ITeamEntryService _teamEntry;
    private readonly TimeProvider _timeProvider;
    private readonly string[] _stepUpExemptPaths;
    private ITeam _selectedTeam;

    /// <summary>Whether the selection has been resolved in this circuit yet: only the first resolution is the caller arriving (Tharga/Team#602).</summary>
    private bool _arrived;

    /// <summary>The step-up the selection waits for, and the page the circuit was on then; going to another page does it (Tharga/Team#602).</summary>
    private AwaitedStepUp _awaited;

    private sealed record AwaitedStepUp(TeamEntryRefusal Refusal, string On);

    public TeamStateService(ITeamService teamService, NavigationManager navigationManager, ILocalStorageService localStorageService, IJSRuntime jSRuntime, AuthenticationStateProvider authenticationStateProvider, IOptions<ThargaBlazorOptions> options, ILogger<TeamStateService> logger = null, ITeamEntryService teamEntry = null, TimeProvider timeProvider = null, ThargaAuthOptions authOptions = null)
    {
        _teamEntry = teamEntry;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _teamService = teamService;
        _navigationManager = navigationManager;
        _localStorageService = localStorageService;
        _jSRuntime = jSRuntime;
        _authenticationStateProvider = authenticationStateProvider;
        _options = options.Value;
        _logger = logger;
        _stepUpExemptPaths = TeamEntryNavigation.ExemptPaths(_options, authOptions);

        if (_teamEntry != null && _options.TeamEntry.StepUpOnNavigation) _navigationManager.LocationChanged += OnLocationChanged;

        _teamService.TeamsListChangedEvent += (s, e) => { TeamsListChangedEvent?.Invoke(s, e); };

        // Bridged so a component never needs the internal ITeamService to hear it. The service raises this
        // when it picks a team itself — auto-selection at sign-in — and subscribers see an ordinary
        // selection change. Routed through SetSelectedTeamAsync rather than assigning the field, so the
        // last-seen stamp and persistence still happen; that is what the selector used to do by hand, and
        // the same-key guard in there stops a redundant round trip.
        // A guard's answer changed and the circuit's claims were brought up to date. Either way round: a selection that was refused can now be made (a step-up
        // was done), so it is resolved again; or the team the caller is working in is refused now (the host's rule changed under them), so it is checked again.
        if (_teamEntry != null) authenticationStateProvider.AuthenticationStateChanged += async _ =>
        {
            try
            {
                if (_selectedTeam == null) await GetSelectedTeamAsync();
                else await RecheckSelectedTeamAsync();
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "The team selection could not be resolved again after the sign-in state changed.");
            }
        };

        // An async lambda on an event that returns void, so nothing awaits it: an exception that escaped would end the circuit.
        _teamService.SelectTeamEvent += async (_, e) =>
        {
            try
            {
                if (e.Team != null) await SetSelectedTeamAsync(e.Team);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "The team the service picked could not be selected.");
            }
        };
    }

    public event EventHandler<TeamsListChangedEventArgs> TeamsListChangedEvent;
    public event EventHandler<SelectedTeamChangedEventArgs> SelectedTeamChangedEvent;

    public async Task<ITeam> GetSelectedTeamAsync()
    {
        var authState = await _authenticationStateProvider.GetAuthenticationStateAsync();
        if (!(authState.User.Identity?.IsAuthenticated ?? false)) return null;

        var (team, notify) = await ResolveAsync(authState.User);

        // Raised outside the lock, and only for a real change. Reading the selection is the natural thing
        // to do from a handler, so a handler calling back in has to be survivable: raising while holding
        // the semaphore queued those calls behind the raiser's own lock, and raising unconditionally made
        // every call produce another one. Together that was unbounded recursion for a caller with no team,
        // where the selection resolves to null and so never settles.
        if (notify) SelectedTeamChangedEvent?.Invoke(this, new SelectedTeamChangedEventArgs(team));

        await StampActivityAsync(team);

        return team;
    }

    /// <summary>Records that the caller is active in <paramref name="team"/>; the team service throttles the write.</summary>
    /// <remarks>
    /// <b>Here, on every resolve, and not only on selection.</b> Reading the selected team is what every page in
    /// a team does, so it is where activity shows — including for someone who never switches teams, whose
    /// member Last Seen used to stay at the day they joined (Tharga/Team#317).
    /// <para>
    /// Outside the lock, so a store round trip doesn't hold up the next reader. Never throws: activity tracking
    /// must not break a page.
    /// </para>
    /// </remarks>
    private async Task StampActivityAsync(ITeam team)
    {
        if (string.IsNullOrEmpty(team?.Key)) return;

        try
        {
            await _teamService.SetMemberLastSeenAsync(team.Key);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not record activity in team {TeamKey}.", team.Key);
        }
    }

    public Task SetOwnMemberLastSeenAsync(string teamKey, DateTime lastActive) => _teamService.SetOwnMemberLastSeenAsync(teamKey, lastActive);

    public bool TryGetSelectedTeam(out ITeam team)
    {
        // Deliberately unsynchronised: a reference read is atomic, and taking the semaphore would make this
        // neither cheap nor synchronous — which is the whole point of it.
        team = _selectedTeam;
        return team != null;
    }

    /// <summary>
    /// Resolves the selection under the lock, reporting what it settled on and whether that is worth an
    /// event. The decision is returned rather than acted on, because the raise belongs outside the lock.
    /// </summary>
    private async Task<(ITeam Team, bool Notify)> ResolveAsync(ClaimsPrincipal principal)
    {
        await _semaphore.WaitAsync();

        try
        {
            var previous = _selectedTeam;

            // Two sets, two purposes. `visibleTeams` (widened for a teams:read holder) decides which
            // *chosen* team is still legitimate; `teams` (own memberships) is the only source for the
            // fallback, so nobody is ever defaulted into a tenant they didn't pick.
            ITeam[] teams = await _teamService.GetAllTeamSummariesAsync();
            var currentTeamKey = principal.Claims.FirstOrDefault(x => x.Type == Constants.TeamKeyCookie)?.Value;
            var visibleTeams = await WithSimulatedTeamAsync(principal, currentTeamKey, await GetVisibleTeamsAsync(principal, teams));

            if (!NeedsResolution(visibleTeams)) return (_selectedTeam, false);

            // While the page is statically rendered there is no browser to read the remembered team from, and nothing here may be settled without it: a
            // fallback would be chosen for a caller who did pick a team. Left unresolved, the interactive render that follows does it (Tharga/Team#516).
            string rememberedTeamKey;
            try
            {
                rememberedTeamKey = await _localStorageService.GetItemAsStringAsync(Constants.SelectedTeamLocalStorageKey);
            }
            catch (Exception ex) when (PrerenderInterop.IsUnavailable(ex))
            {
                return (_selectedTeam, false);
            }

            var arriving = !_arrived;
            _arrived = true;

            var team = TeamSelectionResolver.Resolve(currentTeamKey, rememberedTeamKey, visibleTeams, teams);

            if (team == null && !teams.Any() && _options.AutoCreateFirstTeam)
            {
                team = await _teamService.CreateTeamAsync();
            }

            // The host's rule for who may work in a team (ITeamEntryGuard). The server has already refused to issue a refused team's claims, whatever the
            // cookie says; this keeps the browser honest about it: no team is selected, the reason is available to show, and no cookie is set or page reloaded
            // for a team the caller may not enter. With no guard registered this is skipped.
            if (team != null && _teamEntry != null)
            {
                var decision = await _teamEntry.CheckAsync(team.Key);
                if (!decision.Allowed)
                {
                    _selectedTeam = null;
                    var refusal = new TeamEntryRefusal(team.Key, decision);
                    WaitFor(refusal);

                    // Arriving, and the caller's only team waits for a step-up: there is nothing else to choose, so they are sent to do it now (Tharga/Team#602).
                    if (arriving && decision.Outcome == TeamEntryOutcome.StepUp && visibleTeams.Length == 1 && _options.TeamEntry.StepUpWhenOnlyTeam
                        && await FirstStepUpForAWhileAsync(team.Key))
                    {
                        _teamEntry.StepUp(refusal);
                    }

                    return (null, previous != null);
                }
            }

            _selectedTeam = team;
            WaitFor(null);

            // Refresh only when the cookie doesn't already name this team — otherwise the claims for it
            // have been applied on this request and a reload would be pointless. Nothing is notified on
            // this path: the page is being replaced, so there is no subscriber left to tell.
            if (team != null && team.Key != currentTeamKey)
            {
                await SetTeamCookieAsync(team.Key);
                _navigationManager.Refresh(true);
                return (team, false);
            }

            return (team, HasChanged(previous, team));
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// Asks the guard again about the team the caller is working in, after the circuit's claims changed. When the team is now refused, it stops being the
    /// selection, and a step-up sends the browser to do it at once (<see cref="TeamEntryOptions.StepUpWhenSelectedTeamRefused"/>).
    /// </summary>
    /// <remarks>
    /// Without this the server has already taken the team's claims away, but the selection still names it: every page finds a team and no access to it,
    /// until a reload resolves the selection again (Tharga/Team#602). An allowed answer changes nothing, so a claims refresh for any other reason costs one
    /// check and is otherwise unnoticed. A deny never navigates: the selection is cleared and the refusal is there to show.
    /// </remarks>
    private async Task RecheckSelectedTeamAsync()
    {
        var team = _selectedTeam;
        if (team == null) return;

        var decision = await _teamEntry.CheckAsync(team.Key);
        if (decision.Allowed) return;

        await _semaphore.WaitAsync();
        try
        {
            if (_selectedTeam?.Key != team.Key) return;
            _selectedTeam = null;
        }
        finally
        {
            _semaphore.Release();
        }

        var refusal = new TeamEntryRefusal(team.Key, decision);
        if (decision.Outcome == TeamEntryOutcome.StepUp && _options.TeamEntry.StepUpWhenSelectedTeamRefused)
        {
            _teamEntry.StepUp(refusal);
            return;
        }

        WaitFor(refusal);
        SelectedTeamChangedEvent?.Invoke(this, new SelectedTeamChangedEventArgs(null));
    }

    /// <summary>
    /// Records what the selection now waits for: the step-up of <paramref name="refusal"/>, done when the caller goes to another page, or nothing for an
    /// entered team, a deny or no team.
    /// </summary>
    private void WaitFor(TeamEntryRefusal refusal)
        => _awaited = refusal?.Decision.Outcome == TeamEntryOutcome.StepUp ? new AwaitedStepUp(refusal, CurrentPath()) : null;

    private void OnLocationChanged(object sender, LocationChangedEventArgs e)
    {
        var awaited = _awaited;
        if (awaited == null) return;

        var path = RelativePathOf(e.Location);
        if (path != null && string.Equals(path, awaited.On, StringComparison.OrdinalIgnoreCase)) return;

        // A page that needs no team: the caller is not going to work in it, so the step-up waits for the page after.
        if (TeamEntryNavigation.IsExempt(path, [.. _stepUpExemptPaths, RelativePathOf(awaited.Refusal.Decision.StepUpUrl)]))
        {
            Interlocked.CompareExchange(ref _awaited, awaited with { On = path }, awaited);
            return;
        }

        // The page asked for is already the current one, so it is what the caller comes back to.
        _teamEntry.StepUp(awaited.Refusal);
    }

    private string CurrentPath()
    {
        try
        {
            return RelativePathOf(_navigationManager.Uri);
        }
        catch (InvalidOperationException)
        {
            // Not initialised yet (a check made before the circuit knows its address): any page then counts as another one.
            return null;
        }
    }

    /// <summary>The path of <paramref name="uri"/> on this site, as <see cref="TeamEntryNavigation.PathOf"/> gives it, or null when it is elsewhere.</summary>
    private string RelativePathOf(string uri)
    {
        if (string.IsNullOrEmpty(uri)) return null;

        var end = uri.IndexOfAny(['?', '#']);
        var address = _navigationManager.ToAbsoluteUri(end < 0 ? uri : uri[..end]).ToString();
        var root = _navigationManager.BaseUri;

        if (address.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return TeamEntryNavigation.PathOf(address[root.Length..]);
        return string.Equals(address + "/", root, StringComparison.OrdinalIgnoreCase) ? string.Empty : null;
    }

    public void Dispose() => _navigationManager.LocationChanged -= OnLocationChanged;

    /// <summary>How long after being sent to step up for a team on arrival a browser is not sent again, but shown the notice.</summary>
    internal static readonly TimeSpan StepUpOnArrivalPause = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Whether this browser has not been sent to step up for <paramref name="teamKey"/> on arrival within <see cref="StepUpOnArrivalPause"/>, and if so
    /// records that it is being sent now.
    /// </summary>
    /// <remarks>
    /// A step-up that does not take, because the host's step-up page sends the caller back before the guard sees the change, would otherwise send them
    /// round again on every arrival. The second time they stay, and the notice says why and offers to continue. Kept in the browser, which is the one
    /// thing that survives the trip; when it cannot be read the caller is not sent, which is the behaviour before.
    /// </remarks>
    private async Task<bool> FirstStepUpForAWhileAsync(string teamKey)
    {
        try
        {
            var now = _timeProvider.GetUtcNow();
            var last = await _localStorageService.GetItemAsStringAsync(Constants.StepUpOnArrivalLocalStorageKey);
            var parts = last?.Split('|', 2);
            if (parts is { Length: 2 } && parts[1] == teamKey && long.TryParse(parts[0], out var ticks) && now - new DateTimeOffset(ticks, TimeSpan.Zero) < StepUpOnArrivalPause)
                return false;

            await _localStorageService.SetItemAsStringAsync(Constants.StepUpOnArrivalLocalStorageKey, $"{now.UtcTicks}|{teamKey}");
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not tell whether the browser was just sent to step up for team {TeamKey}; it stays, with the notice.", teamKey);
            return false;
        }
    }

    /// <summary>
    /// Whether the held selection still stands. It must exist, still be visible, and still carry the same
    /// name — a rename leaves the held instance stale even though its key still matches.
    /// </summary>
    private bool NeedsResolution(ITeam[] visibleTeams)
    {
        if (_selectedTeam == null) return true;

        var visible = visibleTeams.FirstOrDefault(x => x.Key == _selectedTeam.Key);
        return visible == null || visible.Name != _selectedTeam.Name;
    }

    /// <summary>
    /// Whether a resolution is worth an event. Name as well as key, because a rename is a change that
    /// subscribers render even though it is the same team.
    /// </summary>
    private static bool HasChanged(ITeam previous, ITeam current)
    {
        return previous?.Key != current?.Key || previous?.Name != current?.Name;
    }

    /// <summary>
    /// Teams the caller may legitimately have selected: their own, widened to every team when they hold
    /// <see cref="SystemTeamScopes.Read"/>. Falls back to own teams if the widened read is refused, so a
    /// claims/enforcement mismatch degrades to today's behaviour instead of breaking the page.
    /// </summary>
    private async Task<ITeam[]> GetVisibleTeamsAsync(ClaimsPrincipal principal, ITeam[] ownTeams)
    {
        if (!TeamVisibility.CanSeeAllTeams(principal)) return ownTeams;

        try
        {
            return await _teamService.GetAllTeamsAsync().ToArrayAsync();
        }
        catch (UnauthorizedAccessException)
        {
            return ownTeams;
        }
    }

    /// <summary>
    /// Adds the selected team to <paramref name="visibleTeams"/> while a simulation is in force for it.
    /// </summary>
    /// <remarks>
    /// Visibility is otherwise judged from the principal, which a simulation has narrowed — so a team reached by
    /// consent or <c>teams:read</c> would drop out and the caller would be moved to a team they never chose, with
    /// the simulation applied there (Tharga/Team#276). <see cref="SimulatedTeamSelection"/> decides from the
    /// caller's real grant; this only supplies the team.
    /// </remarks>
    private async Task<ITeam[]> WithSimulatedTeamAsync(ClaimsPrincipal principal, string currentTeamKey, ITeam[] visibleTeams)
    {
        if (!SimulatedTeamSelection.KeepsSelection(principal, currentTeamKey)) return visibleTeams;
        if (visibleTeams.Any(x => x.Key == currentTeamKey)) return visibleTeams;

        var team = await _teamService.GetTeamByKeyAsync(currentTeamKey);
        return team == null ? visibleTeams : [.. visibleTeams, team];
    }

    private async Task SetTeamCookieAsync(string teamKey)
    {
        // Unguarded on purpose: setting a cookie through eval can only fail when the circuit is already gone, and then
        // there is no page left that the choice could apply to.
#pragma warning disable BL0016
        await _jSRuntime.InvokeVoidAsync("eval", $"document.cookie = '{Constants.SelectedTeamKeyCookie}={teamKey}; path=/'");
#pragma warning restore BL0016
    }

    public Task SetSelectedTeamAsync(ITeam selectedTeam) => SetSelectedTeamAsync(selectedTeam, true);

    public async Task SetSelectedTeamAsync(ITeam selectedTeam, bool reload)
    {
        // Asked before anything is recorded: a refused team gets no last-seen stamp, no remembered choice and no cookie. A deny leaves the caller where they
        // were, with the reason to show. A step-up is the caller's own wish to enter, so the team is remembered as the one they asked for and the browser is
        // sent to do what the guard wants first; the page they come back to is then built for that team.
        if (_teamEntry != null && _selectedTeam?.Key != selectedTeam.Key)
        {
            var decision = await _teamEntry.CheckAsync(selectedTeam.Key);
            if (!decision.Allowed)
            {
                if (decision.Outcome == TeamEntryOutcome.StepUp)
                {
                    await _localStorageService.SetItemAsStringAsync(Constants.SelectedTeamLocalStorageKey, selectedTeam.Key);
                    await SetTeamCookieAsync(selectedTeam.Key);
                    _teamEntry.StepUp(_teamEntry.Refusal);
                }

                return;
            }
        }

        await _teamService.SetMemberLastSeenAsync(selectedTeam.Key);

        if (_selectedTeam?.Key == selectedTeam.Key) return;

        _selectedTeam = selectedTeam;
        WaitFor(null);

        // Remembered across visits whether or not the caller is a member — an explicit choice is theirs
        // to keep. Selection carries no access on its own: a non-member gets scopes only where the team
        // has consented to a role they hold.
        await _localStorageService.SetItemAsStringAsync(Constants.SelectedTeamLocalStorageKey, selectedTeam.Key);

        await SetTeamCookieAsync(selectedTeam.Key);

        if (reload) _navigationManager.Refresh(true);
    }
}
