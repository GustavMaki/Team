namespace Tharga.Team.Blazor.Features.Team;

/// <summary>
/// When <c>TeamSelector</c> offers a way to create a team (Tharga/Team#580).
/// </summary>
/// <remarks>
/// <b>Presentation only.</b> Every mode is still gated on <c>ThargaBlazorOptions.AllowTeamCreation</c>, which the
/// service enforces as well; a mode can only hide the offer, never grant it.
/// </remarks>
public enum CreateTeamLinkMode
{
    /// <summary>A "Create team" link for a caller who belongs to no team, and nothing once they have one. The default.</summary>
    WhenNoTeams,

    /// <summary>
    /// The link for a caller with no team, and a "Create team" entry at the end of the open list for a caller who has
    /// teams. A caller with one team gets the list instead of the team's name, so the entry has somewhere to be.
    /// </summary>
    Always,

    /// <summary>No link and no entry, also for a caller who belongs to no team.</summary>
    Never
}
