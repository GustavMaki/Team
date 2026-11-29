using System.Security.Claims;
using Blazored.LocalStorage;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Radzen;
using Radzen.Blazor;
using Tharga.Team.Blazor.Features.Team;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// Parts of the team pages a host can leave out: <c>TeamComponent</c>'s "Hide teams I have no access to" switch
/// (Tharga/Team#583), and <c>TeamMembersView</c>'s consent selector and team actions, keeping Invite user (Tharga/Team#584).
/// </summary>
public class TeamPagePartsTests : BunitContext
{
    private const string Acme = "acme";
    private const string Globex = "globex";
    private const string Ada = "u1";
    private const string Bob = "u2";
    private const string SwitchSelector = "[name=hideNoAccessTeams]";

    private sealed record Member : ITeamMember
    {
        public string Key { get; init; }
        public string Name { get; init; }
        public Invitation Invitation { get; init; }
        public DateTime? LastSeen { get; init; }
        public MembershipState? State { get; init; } = MembershipState.Member;
        public AccessLevel? AccessLevel { get; init; }
        public string[] TenantRoles { get; init; } = [];
        public string[] ScopeOverrides { get; init; } = [];
    }

    private sealed record Team : ITeam<Member>
    {
        public string Key { get; init; }
        public string Name { get; init; }
        public string Icon { get; init; }
        public Member[] Members { get; init; } = [];
    }

    private sealed class FakeAuthState(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(principal));
    }

    private static async IAsyncEnumerable<T> Stream<T>(IEnumerable<T> items)
    {
        foreach (var item in items) yield return item;
        await Task.CompletedTask;
    }

    /// <summary>Ada owns Acme.</summary>
    private static Team AcmeTeam() => new()
    {
        Key = Acme, Name = "Acme",
        Members =
        [
            new Member { Key = Ada, AccessLevel = AccessLevel.Owner },
            new Member { Key = Bob, AccessLevel = AccessLevel.User }
        ]
    };

    /// <summary>Ada is not in Globex.</summary>
    private static Team GlobexTeam() => new() { Key = Globex, Name = "Globex", Members = [new Member { Key = Bob, AccessLevel = AccessLevel.Owner }] };

    private readonly Mock<ILocalStorageService> _storage = new();

    private void Setup(Team[] teams, string selected = Acme, bool seesAllTeams = false, string[] roles = null, bool rememberedHide = false)
    {
        var directory = new Mock<ITeamDirectoryService>();
        directory.Setup(x => x.GetTeamsAsync<Member>()).Returns(() => Stream<ITeam<Member>>(teams));

        var oversight = new Mock<ITeamOversightService>();
        oversight.Setup(x => x.GetAllTeamsAsync<Member>()).Returns(() => Stream<ITeam<Member>>(teams));

        var selectedTeam = selected == null ? null : teams.First(x => x.Key == selected);
        var state = new Mock<ITeamStateService>();
        state.Setup(x => x.GetSelectedTeamAsync()).ReturnsAsync(selectedTeam);

        var users = new[]
        {
            Mock.Of<IUser>(u => u.Key == Ada && u.EMail == "ada@acme.test" && u.Name == "Ada"),
            Mock.Of<IUser>(u => u.Key == Bob && u.EMail == "bob@acme.test" && u.Name == "Bob")
        };
        var userService = new Mock<IUserService>();
        userService.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(users[0]);
        userService.Setup(x => x.GetTeamMemberUsersAsync()).ReturnsAsync(users);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, Ada),
            new(TeamClaimTypes.Scope, TeamScopes.Manage),
            new(TeamClaimTypes.Scope, TeamScopes.MemberManage)
        };
        if (seesAllTeams) claims.Add(new Claim(TeamClaimTypes.SystemScope, SystemTeamScopes.Read));
        foreach (var role in roles ?? []) claims.Add(new Claim(ClaimTypes.Role, role));

        _storage.Setup(x => x.GetItemAsync<bool>(Constants.HideNoAccessTeamsLocalStorageKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rememberedHide);

        var management = new Mock<ITeamManagementService>();
        management.Setup(x => x.GetAccessRequestsAsync(It.IsAny<string>())).ReturnsAsync((IReadOnlyList<TeamAccessRequest>)[]);
        var requests = new Mock<ITeamAccessRequestService>();
        requests.Setup(x => x.GetMyAccessRequestsAsync()).ReturnsAsync((IReadOnlyList<TeamAccessRequestItem>)[]);

        Services.AddSingleton(directory.Object);
        Services.AddSingleton(Mock.Of<ITeamLifecycleService>());
        Services.AddSingleton(oversight.Object);
        Services.AddSingleton(management.Object);
        Services.AddSingleton(requests.Object);
        Services.AddSingleton(Mock.Of<ITeamInvitationService>());
        Services.AddSingleton(state.Object);
        Services.AddSingleton(userService.Object);
        Services.AddSingleton<AuthenticationStateProvider>(new FakeAuthState(new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))));
        Services.AddSingleton(Options.Create(new ThargaBlazorOptions()));
        Services.AddSingleton<IThargaTextProvider, DefaultThargaTextProvider>();
        Services.AddSingleton(Mock.Of<IIconResolver>());
        Services.AddSingleton(_storage.Object);
        Services.AddLogging();
        Services.AddRadzenComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
    }

    // --- #583: the "Hide teams I have no access to" switch ---

    [Fact]
    public void TheNoAccessSwitch_IsOfferedByDefault_ToACallerWhoSeesATeamWithoutAccess()
    {
        Setup([AcmeTeam(), GlobexTeam()], seesAllTeams: true);

        var list = Render<TeamComponent<Member>>();

        list.WaitForAssertion(() => Assert.NotEmpty(list.FindAll(SwitchSelector)));
        Assert.Contains("Globex", list.Markup);
    }

    /// <summary>The behaviour the option must not cost: by default a remembered "hide" still hides.</summary>
    [Fact]
    public void ARememberedHide_StillHidesTheTeam_ByDefault()
    {
        Setup([AcmeTeam(), GlobexTeam()], seesAllTeams: true, rememberedHide: true);

        var list = Render<TeamComponent<Member>>();

        list.WaitForAssertion(() => Assert.DoesNotContain("Globex", list.Markup));
        Assert.Contains("Acme", list.Markup);
    }

    [Fact]
    public void WithoutTheNoAccessSwitch_ThereIsNoSwitch_AndEveryTeamIsListed()
    {
        Setup([AcmeTeam(), GlobexTeam()], seesAllTeams: true);

        var list = Render<TeamComponent<Member>>(p => p.Add(x => x.ShowHideNoAccessSwitch, false));

        list.WaitForAssertion(() => Assert.Contains("Globex", list.Markup));
        Assert.Empty(list.FindAll(SwitchSelector));
    }

    /// <summary>
    /// A "hide" remembered on a page with the switch would otherwise strand a team out of sight with no switch to bring it
    /// back. It is not read here at all, and not cleared, so the other page keeps it.
    /// </summary>
    [Fact]
    public void WithoutTheNoAccessSwitch_ARememberedHide_IsIgnored_AndNotRead()
    {
        Setup([AcmeTeam(), GlobexTeam()], seesAllTeams: true, rememberedHide: true);

        var list = Render<TeamComponent<Member>>(p => p.Add(x => x.ShowHideNoAccessSwitch, false));

        list.WaitForAssertion(() => Assert.Contains("Acme", list.Markup));
        Assert.Contains("Globex", list.Markup);
        _storage.Verify(x => x.GetItemAsync<bool>(Constants.HideNoAccessTeamsLocalStorageKey, It.IsAny<CancellationToken>()), Times.Never);
        _storage.Verify(x => x.SetItemAsync(Constants.HideNoAccessTeamsLocalStorageKey, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- #584: the members view's header ---

    [Fact]
    public void TheHeader_ByDefault_HasTheConsentSelector_AndTheTeamsActions()
    {
        Setup([AcmeTeam()]);

        var view = Render<TeamMembersView<Member>>();

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        Assert.NotEmpty(view.FindComponents<TeamConsentControl<Member>>());
        var actions = ActionTexts(view);
        Assert.Contains(TeamComponentText.ActionInviteUser.Default, actions);
        Assert.Contains(TeamComponentText.ActionRenameTeam.Default, actions);
        Assert.Contains(TeamComponentText.ActionSetIcon.Default, actions);
    }

    [Fact]
    public void WithoutTheTeamActions_InviteUserIsLeft_AsAPlainButton()
    {
        Setup([AcmeTeam()]);

        var view = Render<TeamMembersView<Member>>(p => p.Add(x => x.ShowTeamActions, false));

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        var menu = view.FindComponent<TeamActionsMenu<Member>>();
        Assert.Empty(menu.FindComponents<RadzenSplitButton>());
        Assert.Equal(TeamComponentText.ActionInviteUser.Default, Assert.Single(menu.FindComponents<RadzenButton>()).Instance.Text);
        Assert.NotEmpty(view.FindComponents<TeamConsentControl<Member>>());
    }

    [Theory]
    [InlineData(nameof(TeamComponentText.ActionSetIcon))]
    [InlineData(nameof(TeamComponentText.ActionRenameTeam))]
    [InlineData(nameof(TeamComponentText.ActionTransferOwnership))]
    [InlineData(nameof(TeamComponentText.ActionLeaveTeam))]
    [InlineData(nameof(TeamComponentText.ActionDeleteTeam))]
    public void WithoutTheTeamActions_NoActionOnTheTeamItselfIsOffered(string action)
    {
        Setup([AcmeTeam()]);
        var text = ((TextKey)typeof(TeamComponentText).GetField(action)!.GetValue(null)!).Default;

        var view = Render<TeamMembersView<Member>>(p => p.Add(x => x.ShowTeamActions, false));

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        Assert.DoesNotContain(text, ActionTexts(view));
    }

    [Fact]
    public void WithoutTheConsentControl_TheSelectorIsGone_AndTheTeamsActionsStay()
    {
        Setup([AcmeTeam()]);

        var view = Render<TeamMembersView<Member>>(p => p.Add(x => x.ShowConsentControl, false));

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        Assert.Empty(view.FindComponents<TeamConsentControl<Member>>());
        Assert.Contains(TeamComponentText.ActionRenameTeam.Default, ActionTexts(view));
    }

    /// <summary>The control case for the next two: a caller with a consent role, outside the team, is offered Request access.</summary>
    [Fact]
    public void RequestAccess_IsOffered_ByDefault_ToACallerWhoMayAsk()
    {
        Setup([GlobexTeam()], selected: Globex, roles: [new ConsentOptions().Roles[0]]);

        var view = Render<TeamMembersView<Member>>();

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        Assert.Contains(TeamAccessRequestText.RequestAccess.Default, ActionTexts(view));
    }

    /// <summary>Request access goes with the consent controls, as #584 asks.</summary>
    [Fact]
    public void WithoutTheConsentControl_RequestAccessIsGoneToo()
    {
        Setup([GlobexTeam()], selected: Globex, roles: [new ConsentOptions().Roles[0]]);

        var view = Render<TeamMembersView<Member>>(p => p.Add(x => x.ShowConsentControl, false));

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        Assert.DoesNotContain(TeamAccessRequestText.RequestAccess.Default, ActionTexts(view));
    }

    /// <summary>And not with the team actions: leaving those out keeps Request access while the consent controls are shown.</summary>
    [Fact]
    public void WithoutTheTeamActions_RequestAccessStays()
    {
        Setup([GlobexTeam()], selected: Globex, roles: [new ConsentOptions().Roles[0]]);

        var view = Render<TeamMembersView<Member>>(p => p.Add(x => x.ShowTeamActions, false));

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        Assert.Contains(TeamAccessRequestText.RequestAccess.Default, ActionTexts(view));
    }

    [Fact]
    public void WithNeither_OnlyInviteUserIsLeft()
    {
        Setup([AcmeTeam()]);

        var view = Render<TeamMembersView<Member>>(p => p
            .Add(x => x.ShowConsentControl, false)
            .Add(x => x.ShowTeamActions, false));

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("[data-team-header]")));
        Assert.Empty(view.FindComponents<TeamConsentControl<Member>>());
        Assert.Equal(new[] { TeamComponentText.ActionInviteUser.Default }, ActionTexts(view));
    }

    [Fact]
    public void WithoutTheHeader_TheOptionsDrawNothing()
    {
        Setup([AcmeTeam()]);

        var view = Render<TeamMembersView<Member>>(p => p
            .Add(x => x.ShowHeader, false)
            .Add(x => x.ShowTeamActions, false));

        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll("tbody tr")));
        Assert.Empty(view.FindAll("[data-team-header]"));
        Assert.Empty(view.FindComponents<TeamActionsMenu<Member>>());
    }

    /// <summary>The list draws its own team header with the same menu, untouched: every action stays there.</summary>
    [Fact]
    public void TheTeamList_KeepsEveryActionInItsOwnHeader()
    {
        Setup([AcmeTeam()]);

        var list = Render<TeamComponent<Member>>();

        list.WaitForAssertion(() => Assert.NotEmpty(list.FindComponents<TeamActionsMenu<Member>>()));
        Assert.All(list.FindComponents<TeamActionsMenu<Member>>(), menu =>
        {
            Assert.True(menu.Instance.ShowTeamActions);
            Assert.True(menu.Instance.ShowRequestAccess);
        });
    }

    /// <summary>What the header's actions menu offers: the button's text, and each item of a split button.</summary>
    private static string[] ActionTexts(IRenderedComponent<TeamMembersView<Member>> view)
    {
        var menu = view.FindComponent<TeamActionsMenu<Member>>();
        var split = menu.FindComponents<RadzenSplitButton>();
        if (split.Count == 0) return [.. menu.FindComponents<RadzenButton>().Select(x => x.Instance.Text)];

        return [split[0].Instance.Text, .. menu.FindComponents<RadzenSplitButtonItem>().Select(x => x.Instance.Text)];
    }
}
