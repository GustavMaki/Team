using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Radzen;
using Radzen.Blazor;
using Tharga.Team;
using Tharga.Team.Blazor.Features.Team;
using Tharga.Team.Blazor.Framework;
using Tharga.Team.MongoDB;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// The selector's "Create team" entry for callers who already have teams (Tharga/Team#580), rendered: where it sits,
/// who gets it, and where it leads.
/// </summary>
public class TeamSelectorCreateTeamEntryTests : BunitContext
{
    private const string Entry = "[data-create-team-entry]";

    private static readonly DefaultTeamEntity Alpha = new() { Key = "alpha", Name = "Alpha", Members = [] };
    private static readonly DefaultTeamEntity Beta = new() { Key = "beta", Name = "Beta", Members = [] };

    [Fact]
    public void ByDefault_ACallerWithTeams_GetsNoEntry()
    {
        var selector = RenderSelector([Alpha, Beta], Alpha);

        Assert.Empty(selector.FindAll(Entry));
        Assert.Single(selector.FindComponents<RadzenDropDown<ITeam>>());
    }

    [Fact]
    public void ByDefault_OneSelectedTeam_IsShownByName_AsBefore()
    {
        var selector = RenderSelector([Alpha], Alpha);

        Assert.Empty(selector.FindComponents<RadzenDropDown<ITeam>>());
        Assert.Contains("Alpha", selector.Markup);
        Assert.Empty(selector.FindAll(Entry));
    }

    [Fact]
    public void Always_EndsTheList_WithTheEntry_BelowTheTeams()
    {
        var selector = RenderSelector([Alpha, Beta], Alpha, CreateTeamLinkMode.Always);

        var entry = selector.Find(Entry);
        Assert.Contains("rz-dropdown-items-wrapper", entry.PreviousElementSibling?.ClassName ?? "");
        Assert.Null(entry.NextElementSibling);
        Assert.Contains(TeamMenuText.CreateTeam.Default, entry.TextContent);
        Assert.NotNull(entry.QuerySelector(".rzi"));
    }

    [Fact]
    public void Always_ShowsACallerWithOneTeam_TheList_WithTheEntry()
    {
        var selector = RenderSelector([Alpha], Alpha, CreateTeamLinkMode.Always);

        Assert.Single(selector.FindComponents<RadzenDropDown<ITeam>>());
        Assert.Single(selector.FindAll(Entry));
    }

    /// <summary>A teamless caller has no list: they get the link, as today, and no entry.</summary>
    [Fact]
    public void Always_ShowsATeamlessCaller_TheLink_AsToday()
    {
        var selector = RenderSelector([], null, CreateTeamLinkMode.Always);

        Assert.Empty(selector.FindAll(Entry));
        var link = selector.Find("a.rz-link");
        Assert.Contains(TeamMenuText.CreateTeam.Default, link.TextContent);
        Assert.Equal("/team", link.GetAttribute("href"));
    }

    [Fact]
    public void Always_KeepsTheEntry_WhenTheListHasASearchBox()
    {
        ITeam[] many = [.. Enumerable.Range(1, TeamSelectorGate.DefaultFilterThreshold).Select(i => new DefaultTeamEntity { Key = $"t{i}", Name = $"Team {i}", Members = [] })];

        var selector = RenderSelector(many, many[0], CreateTeamLinkMode.Always);

        Assert.True(selector.FindComponent<RadzenDropDown<ITeam>>().Instance.AllowFiltering);
        Assert.Single(selector.FindAll(Entry));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Never_OffersNoLinkAndNoEntry(int teamCount)
    {
        var teams = new ITeam[] { Alpha, Beta }.Take(teamCount).ToArray();

        var selector = RenderSelector(teams, teams.FirstOrDefault(), CreateTeamLinkMode.Never);

        Assert.Empty(selector.FindAll(Entry));
        Assert.Empty(selector.FindAll("a.rz-link"));
    }

    /// <summary>The older switch, off, wins over <see cref="CreateTeamLinkMode.Always"/>: a host that set it keeps what it has.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void TheOlderSwitchOff_OffersNothing_EvenUnderAlways(int teamCount)
    {
        var teams = new ITeam[] { Alpha, Beta }.Take(teamCount).ToArray();

        var selector = RenderSelector(teams, teams.FirstOrDefault(), CreateTeamLinkMode.Always, showCreateTeamLink: false);

        Assert.Empty(selector.FindAll(Entry));
        Assert.Empty(selector.FindAll("a.rz-link"));
    }

    /// <summary>
    /// The one input that is a permission. Without it nothing is offered in any mode, and one team is shown by name
    /// again, since the list would have nothing to add.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void WithoutAllowTeamCreation_NothingIsOffered_EvenUnderAlways(int teamCount)
    {
        var teams = new ITeam[] { Alpha, Beta }.Take(teamCount).ToArray();

        var selector = RenderSelector(teams, teams.FirstOrDefault(), CreateTeamLinkMode.Always, allowTeamCreation: false);

        Assert.Empty(selector.FindAll(Entry));
        Assert.Empty(selector.FindAll("a.rz-link"));
        Assert.Equal(teamCount == 2, selector.FindComponents<RadzenDropDown<ITeam>>().Any());
    }

    [Fact]
    public void TheEntry_InvokesTheHostsCallback_AndClosesTheList()
    {
        var requested = 0;

        var selector = RenderSelector([Alpha, Beta], Alpha, CreateTeamLinkMode.Always,
            createTeamRequested: EventCallback.Factory.Create(this, () => requested++));
        var navigation = Services.GetRequiredService<NavigationManager>();
        var before = navigation.Uri;
        selector.Find($"{Entry} a").Click();

        Assert.Equal(1, requested);
        Assert.Equal(before, navigation.Uri);
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "Radzen.closePopup");
    }

    [Fact]
    public void TheEntry_LinksToTheConfiguredPath_WithoutACallback()
    {
        var selector = RenderSelector([Alpha, Beta], Alpha, CreateTeamLinkMode.Always, createTeamPath: "/onboarding");

        Assert.Equal("/onboarding", selector.Find($"{Entry} a").GetAttribute("href"));
    }

    [Fact]
    public void TheEntry_LinksToTheTeamPage_WithNeitherCallbackNorPath()
    {
        var selector = RenderSelector([Alpha, Beta], Alpha, CreateTeamLinkMode.Always);

        Assert.Equal("/team", selector.Find($"{Entry} a").GetAttribute("href"));
    }

    [Fact]
    public void FollowingTheEntryLink_ClosesTheList()
    {
        var selector = RenderSelector([Alpha, Beta], Alpha, CreateTeamLinkMode.Always);

        selector.Find($"{Entry} a").Click();

        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "Radzen.closePopup");
    }

    [Fact]
    public void TheEntrysText_ResolvesThroughTheTextProvider()
    {
        var selector = RenderSelector([Alpha, Beta], Alpha, CreateTeamLinkMode.Always,
            texts: new Translating(new() { [TeamMenuText.CreateTeam.Key] = "New workspace" }));

        Assert.Contains("New workspace", selector.Find(Entry).TextContent);
        Assert.DoesNotContain(TeamMenuText.CreateTeam.Default, selector.Find(Entry).TextContent);
    }

    private IRenderedComponent<TeamSelector> RenderSelector(
        ITeam[] teams,
        ITeam selected,
        CreateTeamLinkMode? mode = null,
        bool? showCreateTeamLink = null,
        bool allowTeamCreation = true,
        string createTeamPath = null,
        EventCallback? createTeamRequested = null,
        IThargaTextProvider texts = null)
    {
        var directory = new Mock<ITeamDirectoryService>();
        directory.Setup(x => x.GetTeamPageAsync(It.IsAny<TeamPageRequest>())).ReturnsAsync(new TeamPage([.. teams.Select(TeamSummary.Of)], null));
        directory.Setup(x => x.IsSuspendedAsync(It.IsAny<string>())).ReturnsAsync(false);

        var state = new Mock<ITeamStateService>();
        state.Setup(x => x.GetSelectedTeamAsync()).ReturnsAsync(selected);

        Services.AddSingleton(directory.Object);
        Services.AddSingleton(state.Object);
        Services.AddSingleton(Mock.Of<ITeamOversightService>());
        Services.AddSingleton(Mock.Of<IIconResolver>());
        Services.AddSingleton(texts ?? new DefaultThargaTextProvider());
        Services.AddSingleton<IOptions<ThargaBlazorOptions>>(Options.Create(new ThargaBlazorOptions
        {
            AllowTeamCreation = allowTeamCreation,
            CreateTeamPath = createTeamPath
        }));
        Services.AddRadzenComponents();

        // Radzen's dropdown calls Radzen.preventArrows on first render; strict mode throws on it.
        JSInterop.Mode = JSRuntimeMode.Loose;
        this.AddAuthorization().SetAuthorized("alice");

        return Render<TeamSelector>(p =>
        {
            if (mode != null) p.Add(x => x.CreateTeamLink, mode.Value);
            if (showCreateTeamLink != null) p.Add(x => x.ShowCreateTeamLink, showCreateTeamLink.Value);
            if (createTeamRequested != null) p.Add(x => x.CreateTeamRequested, createTeamRequested.Value);
        });
    }

    private sealed class Translating(Dictionary<string, string> texts) : IThargaTextProvider
    {
        public Task<string> GetAsync(TextKey key) => Task.FromResult(texts.GetValueOrDefault(key.Key) ?? key.Default);
    }
}
