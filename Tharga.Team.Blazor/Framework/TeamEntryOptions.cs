namespace Tharga.Team.Blazor.Framework;

/// <summary>Settings for <see cref="ITeamEntryGuard"/>, the host's rule for who may work in a team. Nothing here matters until a guard is registered.</summary>
public sealed class TeamEntryOptions
{
    /// <summary>
    /// Whether a registered guard is asked. Default <c>true</c>. Set it to <c>false</c> to switch the guard off without removing it, for a host whose
    /// guard misbehaves: team entry then works as it did before one was registered.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// What happens when the guard throws. Default <see cref="TeamEntryErrorBehavior.Deny"/>: a guard is a restriction the host chose, and one that cannot
    /// answer must not quietly let everybody in. <see cref="TeamEntryErrorBehavior.Allow"/> favours availability, for a guard that depends on something that
    /// can be down. Either way the error is logged and audited.
    /// </summary>
    public TeamEntryErrorBehavior OnError { get; set; } = TeamEntryErrorBehavior.Deny;

    /// <summary>
    /// How long an allow or a deny is remembered per user, session and team on this instance. Default 30 seconds. <see cref="TimeSpan.Zero"/> asks the guard
    /// every time. A longer time is cheaper and means another instance learns of a change later; <see cref="ITeamEntryGuardState.InvalidateAsync"/> shortens
    /// that. A step-up is never answered from here, since the caller may complete it on another instance; it is only kept to audit it once per window.
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether the team selector shows a team the guard answered with a step-up as the selected team, with the badge, when the selection resolves to it on
    /// arrival (it was the last one chosen, or it is the only one). Default <c>true</c> (Tharga/Team#602). <c>false</c> shows no team selected, as before.
    /// </summary>
    /// <remarks>
    /// <b>Shown, not entered.</b> The team's claims are still not issued and <c>ITeamStateService</c> still reports no selected team, so nothing can be done
    /// in it; the selector only says which team is waiting and why. The caller's other teams stay in the list. A deny is never shown as selected.
    /// </remarks>
    public bool ShowStepUpTeamAsSelected { get; set; } = true;

    /// <summary>
    /// Whether going to another page of the application while the selected team waits for a step-up sends the browser to the step-up, with the page asked
    /// for to come back to. Default <c>true</c> (Tharga/Team#602): with the team waiting for a step-up, the first attempt to work in it is the moment to do it.
    /// <c>false</c> leaves the caller where they are, with the notice's Continue button and the selector, as before.
    /// </summary>
    /// <remarks>
    /// Only a move to another path counts, so a page that rewrites its own query string sends nobody away. The library's own pages that need no team do not
    /// count either: the team page (<c>ThargaBlazorOptions.TeamPath</c>), the profile (<c>ProfilePath</c>), the page for creating a team
    /// (<c>CreateTeamPath</c>), the library's sign-out path and the step-up page itself. Choosing another team in the selector is not a navigation, so the
    /// caller's other teams stay reachable. It follows the selection only: <c>ITeamEntryService.CheckAsync</c> called for any other reason sends nobody
    /// anywhere. A deny never navigates.
    /// </remarks>
    public bool StepUpOnNavigation { get; set; } = true;

    /// <summary>
    /// Whether a caller whose only team is answered with a step-up is sent to the step-up straight away, rather than shown the notice and a selector holding
    /// that one team. Default <c>true</c> (Tharga/Team#602): there is nothing else to choose. <c>false</c> keeps the notice, as before.
    /// </summary>
    /// <remarks>
    /// Only on arrival, the first time the selection is resolved on a page load: a reconnect or a claims refresh later never sends anyone away from the page
    /// they are on. At most once per team every two minutes in a browser: a caller who comes back from the step-up still refused sees the notice and the
    /// reason instead of being sent round again, so a step-up that does not take cannot become a loop.
    /// </remarks>
    public bool StepUpWhenOnlyTeam { get; set; } = true;

    /// <summary>
    /// Whether a caller working in a team that the guard starts answering with a step-up is sent to the step-up at once, coming back to the page they were
    /// on. Default <c>true</c> (Tharga/Team#602): the host's rule changed under them, say the team now requires a stronger sign-in, and the circuit has
    /// already lost the team's claims, so the page they are on can no longer be used. <c>false</c> clears the selection and leaves the step-up to the next
    /// move to another page (<see cref="StepUpOnNavigation"/>) or the notice's Continue button.
    /// </summary>
    /// <remarks>
    /// It acts when the circuit's claims are refreshed, which <see cref="ITeamEntryGuardState.InvalidateAsync"/> does at once on this instance (and, with a
    /// relay of <c>ITeamEntryNotifier</c>, on others); otherwise at the next revalidation. A deny never navigates: the selection is cleared and the refusal
    /// is there to show.
    /// </remarks>
    public bool StepUpWhenSelectedTeamRefused { get; set; } = true;
}

/// <summary>What happens to team entry when <see cref="ITeamEntryGuard"/> throws.</summary>
public enum TeamEntryErrorBehavior
{
    /// <summary>Entry is refused. The default.</summary>
    Deny,

    /// <summary>Entry is allowed, as if no guard were registered.</summary>
    Allow
}
