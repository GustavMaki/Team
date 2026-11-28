namespace Tharga.Team.Blazor.Features.Team;

/// <summary>
/// Where the member grid of <c>TeamComponent</c> and <c>TeamMembersView</c> offers a member's tenant roles and scope overrides for editing
/// (Tharga/Team#577). <c>ShowRoles</c> and <c>ShowScopeOverrides</c> still decide which of the two are offered at all.
/// </summary>
public enum RolesAndScopesPlacement
{
    /// <summary>A column for each, with an editor on every row the caller may change. The default.</summary>
    Columns,

    /// <summary>
    /// No columns. An <b>Edit roles &amp; scopes</b> entry in each member row's menu opens the same editors in a dialog, on the rows the columns would
    /// have been editable on. Suits a grid that is wide already, since the editors are changed seldom.
    /// </summary>
    Menu
}
