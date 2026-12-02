using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Tharga.Team;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Features.Team;

/// <inheritdoc />
/// <remarks>
/// <b>Asks as the builder of the claims does</b>, through the same evaluator and its cache, so the browser and the server agree and a page that asks
/// again within the cache window costs nothing. It is not where entry is enforced.
/// <para>
/// <b>Going to another page while the refusal is a step-up sends the browser to the step-up</b> (Tharga/Team#602, <see cref="TeamEntryOptions.StepUpOnNavigation"/>).
/// Navigation is the one thing every attempt to work in the team has in common, whatever the host's pages are, and it is a moment the caller chose, so
/// nobody is sent away from a page they are reading. Only a change of path counts: a page that rewrites its own query string is not the caller going
/// anywhere. Choosing another team in the selector does not navigate, so the caller's other teams stay reachable.
/// </para>
/// </remarks>
internal sealed class TeamEntryService : ITeamEntryService, IDisposable
{
    public const string ReturnUrlPlaceholder = "{returnUrl}";

    private readonly TeamEntryEvaluator _evaluator;
    private readonly AuthenticationStateProvider _authenticationStateProvider;
    private readonly NavigationManager _navigationManager;
    private readonly IUserService _userService;

    /// <summary>The path the circuit was on when the refusal was decided; going anywhere else is what <see cref="OnLocationChanged"/> acts on.</summary>
    private string _refusedOn;

    public TeamEntryService(TeamEntryEvaluator evaluator, AuthenticationStateProvider authenticationStateProvider, NavigationManager navigationManager, IUserService userService = null)
    {
        _evaluator = evaluator;
        _authenticationStateProvider = authenticationStateProvider;
        _navigationManager = navigationManager;
        _userService = userService;

        // With no guard, or one switched off, there is never a refusal to act on, so nothing is followed.
        if (evaluator.Active) navigationManager.LocationChanged += OnLocationChanged;
    }

    public TeamEntryRefusal Refusal { get; private set; }

    public event EventHandler<TeamEntryRefusal> RefusalChanged;

    public async Task<TeamEntryDecision> CheckAsync(string teamKey, CancellationToken cancellationToken = default)
    {
        if (!_evaluator.Active || string.IsNullOrEmpty(teamKey)) return TeamEntryDecision.Allow;

        // Read at the moment of each check and never kept, so there is nothing to go stale: a later change is read by the next check.
#pragma warning disable BL0013
        var principal = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (principal.Identity?.IsAuthenticated != true) return TeamEntryDecision.Allow;
#pragma warning restore BL0013

        var user = _userService == null ? null : await _userService.GetCurrentUserAsync(principal, recordActivity: false);
        var decision = await _evaluator.EvaluateAsync(principal, user?.Key, teamKey, cancellationToken);

        // Whatever the circuit is let into clears an earlier refusal: the caller is working in a team, so there is nothing left to explain.
        Set(decision.Allowed ? null : new TeamEntryRefusal(teamKey, decision));

        return decision;
    }

    public void StepUp(TeamEntryRefusal refusal)
    {
        var url = refusal?.Decision.StepUpUrl;
        if (refusal?.Decision.Outcome != TeamEntryOutcome.StepUp || string.IsNullOrWhiteSpace(url)) return;

        // The page the caller is on, as a path on this site that the library made, so the host's step-up page can send them back.
        var back = "/" + _navigationManager.ToBaseRelativePath(_navigationManager.Uri);

        _navigationManager.NavigateTo(url.Replace(ReturnUrlPlaceholder, Uri.EscapeDataString(back), StringComparison.Ordinal), forceLoad: true);
    }

    private void Set(TeamEntryRefusal refusal)
    {
        if (Equals(Refusal, refusal)) return;

        Refusal = refusal;
        _refusedOn = refusal == null ? null : CurrentPath();
        RefusalChanged?.Invoke(this, refusal);
    }

    private void OnLocationChanged(object sender, LocationChangedEventArgs e)
    {
        var refusal = Refusal;
        if (refusal?.Decision.Outcome != TeamEntryOutcome.StepUp || !_evaluator.Options.StepUpOnNavigation) return;
        if (string.Equals(PathOf(e.Location), _refusedOn, StringComparison.OrdinalIgnoreCase)) return;

        // The page asked for is already the current one, so it is what the caller comes back to.
        StepUp(refusal);
    }

    private string CurrentPath()
    {
        try
        {
            return PathOf(_navigationManager.Uri);
        }
        catch (InvalidOperationException)
        {
            // Not initialised yet (a check made before the circuit knows its address): any page then counts as another one.
            return null;
        }
    }

    private static string PathOf(string uri)
    {
        if (string.IsNullOrEmpty(uri)) return null;
        if (Uri.TryCreate(uri, UriKind.Absolute, out var absolute)) return absolute.AbsolutePath;

        var end = uri.IndexOfAny(['?', '#']);
        return end < 0 ? uri : uri[..end];
    }

    public void Dispose() => _navigationManager.LocationChanged -= OnLocationChanged;
}
