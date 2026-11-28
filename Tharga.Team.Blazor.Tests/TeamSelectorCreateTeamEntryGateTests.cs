using Tharga.Team.Blazor.Features.Team;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// The rules behind the selector's "Create team" entry for callers who already have teams (Tharga/Team#580):
/// which mode applies, when the teamless link and the list's entry are offered, and that one team gives way to
/// the list when the entry is offered.
/// </summary>
public class TeamSelectorCreateTeamEntryGateTests
{
    [Theory]
    [InlineData(CreateTeamLinkMode.WhenNoTeams)]
    [InlineData(CreateTeamLinkMode.Always)]
    [InlineData(CreateTeamLinkMode.Never)]
    public void EffectiveMode_IsTheModeAsSet_WhileTheOlderSwitchIsOn(CreateTeamLinkMode mode)
    {
        Assert.Equal(mode, TeamSelectorGate.EffectiveMode(mode, showLink: true));
    }

    /// <summary>A host that hid the link with the older switch keeps it hidden, whatever mode it also sets.</summary>
    [Theory]
    [InlineData(CreateTeamLinkMode.WhenNoTeams)]
    [InlineData(CreateTeamLinkMode.Always)]
    [InlineData(CreateTeamLinkMode.Never)]
    public void EffectiveMode_IsNever_WhenTheOlderSwitchIsOff(CreateTeamLinkMode mode)
    {
        Assert.Equal(CreateTeamLinkMode.Never, TeamSelectorGate.EffectiveMode(mode, showLink: false));
    }

    [Fact]
    public void TheDefaultMode_IsWhenNoTeams()
    {
        Assert.Equal(CreateTeamLinkMode.WhenNoTeams, default(CreateTeamLinkMode));
    }

    [Theory]
    [InlineData(CreateTeamLinkMode.WhenNoTeams, true)]
    [InlineData(CreateTeamLinkMode.Always, true)]
    [InlineData(CreateTeamLinkMode.Never, false)]
    public void TheTeamlessLink_IsOfferedInEveryModeButNever(CreateTeamLinkMode mode, bool expected)
    {
        Assert.Equal(expected, TeamSelectorGate.ShowCreateTeamLink(0, allowTeamCreation: true, mode));
    }

    [Theory]
    [InlineData(CreateTeamLinkMode.WhenNoTeams)]
    [InlineData(CreateTeamLinkMode.Always)]
    [InlineData(CreateTeamLinkMode.Never)]
    public void TheTeamlessLink_IsNeverOffered_WithoutAllowTeamCreation(CreateTeamLinkMode mode)
    {
        Assert.False(TeamSelectorGate.ShowCreateTeamLink(0, allowTeamCreation: false, mode));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void TheTeamlessLink_IsNotOffered_ToACallerWithTeams_EvenUnderAlways(int teamCount)
    {
        Assert.False(TeamSelectorGate.ShowCreateTeamLink(teamCount, allowTeamCreation: true, CreateTeamLinkMode.Always));
    }

    /// <summary>The older overload is the same rule as <see cref="CreateTeamLinkMode.WhenNoTeams"/>, so nothing changes for a host that sets no mode.</summary>
    [Theory]
    [InlineData(0, true, true)]
    [InlineData(0, true, false)]
    [InlineData(0, false, true)]
    [InlineData(2, true, true)]
    public void TheOlderOverload_MatchesWhenNoTeams(int teamCount, bool allowTeamCreation, bool showLink)
    {
        Assert.Equal(
            TeamSelectorGate.ShowCreateTeamLink(teamCount, allowTeamCreation, showLink),
            TeamSelectorGate.ShowCreateTeamLink(teamCount, allowTeamCreation, TeamSelectorGate.EffectiveMode(CreateTeamLinkMode.WhenNoTeams, showLink)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(50)]
    public void TheEntry_IsOffered_UnderAlways_ToACallerWithTeams(int teamCount)
    {
        Assert.True(TeamSelectorGate.ShowCreateTeamEntry(teamCount, allowTeamCreation: true, CreateTeamLinkMode.Always));
    }

    [Theory]
    [InlineData(CreateTeamLinkMode.WhenNoTeams)]
    [InlineData(CreateTeamLinkMode.Never)]
    public void TheEntry_IsNotOffered_InAnyOtherMode(CreateTeamLinkMode mode)
    {
        Assert.False(TeamSelectorGate.ShowCreateTeamEntry(3, allowTeamCreation: true, mode));
    }

    [Fact]
    public void TheEntry_IsNotOffered_WithoutAllowTeamCreation()
    {
        Assert.False(TeamSelectorGate.ShowCreateTeamEntry(3, allowTeamCreation: false, CreateTeamLinkMode.Always));
    }

    /// <summary>A caller with no team has no list to end with an entry; the link is theirs.</summary>
    [Fact]
    public void TheEntry_IsNotOffered_ToATeamlessCaller()
    {
        Assert.False(TeamSelectorGate.ShowCreateTeamEntry(0, allowTeamCreation: true, CreateTeamLinkMode.Always));
    }

    /// <summary>
    /// One team, already selected: the name, unless the list has the entry to offer, when the list is shown instead.
    /// Otherwise the caller most likely to want a second team would be the one who never sees the entry.
    /// </summary>
    [Fact]
    public void OneSelectedTeam_GivesWayToTheList_WhenTheEntryIsOffered()
    {
        Assert.True(TeamSelectorGate.ShowSelectedTeamName(1, hasSelection: true, offersCreateEntry: false));
        Assert.False(TeamSelectorGate.ShowPicker(1, hasSelection: true, offersCreateEntry: false));

        Assert.False(TeamSelectorGate.ShowSelectedTeamName(1, hasSelection: true, offersCreateEntry: true));
        Assert.True(TeamSelectorGate.ShowPicker(1, hasSelection: true, offersCreateEntry: true));
    }

    /// <summary>The #214 property still holds with the new input: every state with a visible team is claimed by exactly one branch.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(50)]
    public void WithTeamsVisible_ExactlyOneBranchRenders_WithOrWithoutTheEntry(int teamCount)
    {
        foreach (var hasSelection in new[] { true, false })
        foreach (var offersCreateEntry in new[] { true, false })
        {
            var branches = new[]
            {
                TeamSelectorGate.ShowSelectedTeamName(teamCount, hasSelection, offersCreateEntry),
                TeamSelectorGate.ShowPicker(teamCount, hasSelection, offersCreateEntry)
            };

            Assert.True(branches.Count(x => x) == 1,
                $"{teamCount} team(s), selection={hasSelection}, entry={offersCreateEntry} is claimed by {branches.Count(x => x)} branches.");
        }
    }
}
