namespace Tharga.Team.Blazor.Framework;

internal static class Constants
{
    public const string TeamKeyCookie = TeamClaimTypes.SelectedTeamKey;
    public const string SelectedTeamKeyCookie = "selected_team_id";
    /// <summary>The query parameter newly minted invitation links use. Short because the link is read by people.</summary>
    public const string TeamInviteToken = "tic";

    /// <summary>
    /// The parameter links minted before 3.20 use. Still accepted, and still the key the code is stashed
    /// under while the invitee signs in -- invitations already sent must keep working.
    /// </summary>
    public const string TeamInviteCode = "TeamInviteCode";
    public const string SelectedTeamLocalStorageKey = "SelectedTeam";

    /// <summary>The team page's "hide teams I have no access to" switch, remembered per browser.</summary>
    public const string HideNoAccessTeamsLocalStorageKey = "HideNoAccessTeams";

    /// <summary>When, and for which team, the browser was last sent to step up on arrival (Tharga/Team#602), so a step-up that does not take is not a loop.</summary>
    public const string StepUpOnArrivalLocalStorageKey = "TeamEntryStepUpOnArrival";
}