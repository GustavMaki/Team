using System.Security.Claims;
using Blazored.LocalStorage;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Radzen;
using Radzen.Blazor;
using Tharga.Blazor.Framework.Buttons;
using Tharga.Team.Blazor.Features.Team;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// A member's roles and scope overrides, edited from the row's menu instead of two columns (Tharga/Team#577): the columns stay the default, the menu entry
/// is on exactly the rows the columns are editable on, and the dialog saves what changed through the same calls.
/// </summary>
public class MemberRolesAndScopesTests : BunitContext
{
    private const string Acme = "acme";
    private const string Ada = "u1";
    private const string Bob = "u2";
    private const string Cy = "u3";
    private const string Approver = "Approver";
    private const string Entry = "Edit roles & scopes";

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

    /// <summary>Ada owns the team, Bob is a user, Cy an administrator.</summary>
    private static Team AcmeTeam() => new()
    {
        Key = Acme, Name = "Acme",
        Members =
        [
            new Member { Key = Ada, AccessLevel = AccessLevel.Owner },
            new Member { Key = Bob, AccessLevel = AccessLevel.User },
            new Member { Key = Cy, AccessLevel = AccessLevel.Administrator }
        ]
    };

    private readonly Mock<ITeamManagementService> _management = new();

    /// <summary>The caller is Cy, so the owner's row and the caller's own are both there to be left out.</summary>
    private IRenderedComponent<RadzenDialog> Setup(string caller = Cy, bool canManageMembers = true, bool withRoles = true)
    {
        var team = AcmeTeam();
        var directory = new Mock<ITeamDirectoryService>();
        directory.Setup(x => x.GetTeamsAsync<Member>()).Returns(() => Stream<ITeam<Member>>([team]));
        var state = new Mock<ITeamStateService>();
        state.Setup(x => x.GetSelectedTeamAsync()).ReturnsAsync(team);

        var users = new[]
        {
            Mock.Of<IUser>(u => u.Key == Ada && u.EMail == "ada@acme.test" && u.Name == "Ada"),
            Mock.Of<IUser>(u => u.Key == Bob && u.EMail == "bob@acme.test" && u.Name == "Bob"),
            Mock.Of<IUser>(u => u.Key == Cy && u.EMail == "cy@acme.test" && u.Name == "Cy")
        };
        var userService = new Mock<IUserService>();
        userService.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(users.Single(x => x.Key == caller));
        userService.Setup(x => x.GetTeamMemberUsersAsync()).ReturnsAsync(users);

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, caller), new(TeamClaimTypes.Scope, TeamScopes.Manage) };
        if (canManageMembers) claims.Add(new Claim(TeamClaimTypes.Scope, TeamScopes.MemberManage));

        var roles = new TenantRoleRegistry();
        if (withRoles) roles.Register(Approver, "data:approve");
        var scopes = new ScopeRegistry();
        scopes.Register("data:read", AccessLevel.Viewer);
        scopes.Register("data:write", AccessLevel.Administrator);
        scopes.RegisterGrantOnly("data:approve");
        scopes.SetRoleRegistry(roles);

        _management.Setup(x => x.GetAccessRequestsAsync(It.IsAny<string>())).ReturnsAsync((IReadOnlyList<TeamAccessRequest>)[]);

        Services.AddSingleton(directory.Object);
        Services.AddSingleton(Mock.Of<ITeamLifecycleService>());
        Services.AddSingleton(Mock.Of<ITeamOversightService>());
        Services.AddSingleton(_management.Object);
        Services.AddSingleton(Mock.Of<ITeamAccessRequestService>());
        Services.AddSingleton(Mock.Of<ITeamInvitationService>());
        Services.AddSingleton(state.Object);
        Services.AddSingleton(userService.Object);
        Services.AddSingleton<ITenantRoleRegistry>(roles);
        Services.AddSingleton<IScopeRegistry>(scopes);
        Services.AddSingleton<AuthenticationStateProvider>(new FakeAuthState(new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))));
        Services.AddSingleton(Options.Create(new ThargaBlazorOptions()));
        Services.AddSingleton<IThargaTextProvider, DefaultThargaTextProvider>();
        Services.AddSingleton(Mock.Of<IIconResolver>());
        Services.AddSingleton(Mock.Of<ILocalStorageService>());
        Services.AddLogging();
        Services.AddRadzenComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));

        return Render<RadzenDialog>();
    }

    private IRenderedComponent<TeamMembersView<Member>> RenderView(RolesAndScopesPlacement placement, bool showRoles = true, bool showScopeOverrides = true)
    {
        var view = Render<TeamMembersView<Member>>(p => p
            .Add(x => x.ShowRoles, showRoles)
            .Add(x => x.ShowScopeOverrides, showScopeOverrides)
            .Add(x => x.RolesAndScopesPlacement, placement));
        view.WaitForAssertion(() => Assert.Equal(3, view.FindAll("tbody tr").Count));
        return view;
    }

    private static string[] Headers(IRenderedComponent<TeamMembersView<Member>> view)
        => [.. view.FindAll("thead th").Select(x => x.TextContent.Trim())];

    /// <summary>Every place a row action is drawn: a lone button, a split button's primary half, an item in its menu.</summary>
    private static string[] Actions(IRenderedComponent<TeamMembersView<Member>> view)
        => [
            .. view.FindComponents<RadzenSplitButton>().Select(x => x.Instance.Text),
            .. view.FindComponents<RadzenSplitButtonItem>().Select(x => x.Instance.Text),
            .. view.FindComponents<RadzenButton>().Select(x => x.Instance.Text)
        ];

    /// <summary>Clicks the entry on Bob's row. Not awaited by the caller until the dialog is closed, since opening a dialog waits for it to close.</summary>
    private static Task OpenTheEntry(IRenderedComponent<TeamMembersView<Member>> view)
    {
        var bobsActions = view.FindComponents<RadzenSplitButton>().Single(x => x.Instance.Text == Entry);
        return view.InvokeAsync(() => bobsActions.Instance.Click.InvokeAsync(null));
    }

    private static Task CancelAsync(IRenderedComponent<MemberRolesAndScopesDialog> dialog)
        => dialog.InvokeAsync(() => dialog.FindComponent<CancelButton>().FindComponent<RadzenButton>().Instance.Click.InvokeAsync(null));

    private static IRenderedComponent<MemberRolesAndScopesDialog> TheDialog(IRenderedComponent<RadzenDialog> dialogs)
    {
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindComponents<MemberRolesAndScopesDialog>()));
        return dialogs.FindComponent<MemberRolesAndScopesDialog>();
    }

    private static Task SaveAsync(IRenderedComponent<MemberRolesAndScopesDialog> dialog)
        => dialog.InvokeAsync(() => dialog.FindComponents<RadzenButton>().Single(x => x.Instance.Text == "Save").Instance.Click.InvokeAsync(null));

    // --- the grid ---

    [Fact]
    public void ByDefault_TheEditorsAreColumns_AndTheMenuHasNoEntry()
    {
        Setup();

        var view = RenderView(default);

        Assert.Contains("Roles", Headers(view));
        Assert.Contains("Scope Overrides", Headers(view));
        Assert.NotEmpty(view.FindComponents<RoleEditor>());
        Assert.DoesNotContain(Entry, Actions(view));
    }

    [Fact]
    public void InTheMenu_TheColumnsAreGone()
    {
        Setup();

        var view = RenderView(RolesAndScopesPlacement.Menu);

        Assert.DoesNotContain("Roles", Headers(view));
        Assert.DoesNotContain("Scope Overrides", Headers(view));
        Assert.Empty(view.FindComponents<RoleEditor>());
        Assert.Empty(view.FindComponents<ScopeOverrideEditor>());
    }

    /// <summary>Bob's row only: never the owner's, never the caller's own, as with the column editors.</summary>
    [Fact]
    public void InTheMenu_TheEntryIsOnTheRowsTheColumnsCouldEdit()
    {
        Setup();

        var view = RenderView(RolesAndScopesPlacement.Menu);

        Assert.Single(Actions(view), x => x == Entry);
        var bobsRow = view.FindAll("tbody tr").Single(x => x.TextContent.Contains("bob@acme.test"));
        Assert.Contains(Entry, bobsRow.TextContent);
    }

    /// <summary>It goes before the actions that take access away, so it is the primary half where it is offered.</summary>
    [Fact]
    public void InTheMenu_TheEntryComesBeforeSuspendAndRemove()
    {
        Setup();

        var view = RenderView(RolesAndScopesPlacement.Menu);

        var bobsActions = view.FindComponents<RadzenSplitButton>().Single(x => x.Instance.Text == Entry);
        Assert.DoesNotContain(bobsActions.FindComponents<RadzenSplitButtonItem>(), x => x.Instance.Text == Entry);
    }

    [Fact]
    public void InTheMenu_ACallerWhoCannotManageMembers_GetsNoEntry()
    {
        Setup(canManageMembers: false);

        var view = RenderView(RolesAndScopesPlacement.Menu);

        Assert.DoesNotContain(Entry, Actions(view));
    }

    [Fact]
    public void InTheMenu_WithNeitherEditorAskedFor_ThereIsNoEntry()
    {
        Setup();

        var view = RenderView(RolesAndScopesPlacement.Menu, showRoles: false, showScopeOverrides: false);

        Assert.DoesNotContain(Entry, Actions(view));
    }

    /// <summary>The same gate as the roles column: asked for, but no roles to choose from, is not offered.</summary>
    [Fact]
    public void InTheMenu_WithRolesAskedForButNoneDefined_AndNoOverrides_ThereIsNoEntry()
    {
        Setup(withRoles: false);

        var view = RenderView(RolesAndScopesPlacement.Menu, showRoles: true, showScopeOverrides: false);

        Assert.DoesNotContain(Entry, Actions(view));
    }

    [Fact]
    public void TheTeamList_HandsThePlacementToEachTeamsMembers()
    {
        Setup();

        var list = Render<TeamComponent<Member>>(p => p.Add(x => x.RolesAndScopesPlacement, RolesAndScopesPlacement.Menu));

        list.WaitForAssertion(() => Assert.NotEmpty(list.FindComponents<TeamMembersView<Member>>()));
        Assert.All(list.FindComponents<TeamMembersView<Member>>(), x => Assert.Equal(RolesAndScopesPlacement.Menu, x.Instance.RolesAndScopesPlacement));
    }

    // --- the dialog ---

    [Fact]
    public async Task TheDialog_ShowsOnlyTheEditorsOffered()
    {
        var dialogs = Setup();
        var view = RenderView(RolesAndScopesPlacement.Menu, showRoles: true, showScopeOverrides: false);

        var open = OpenTheEntry(view);

        var dialog = TheDialog(dialogs);
        Assert.Single(dialog.FindAll("[data-member-roles]"));
        Assert.Empty(dialog.FindAll("[data-member-scope-overrides]"));
        await CancelAsync(dialog);
        await open;
    }

    [Fact]
    public async Task Saving_SetsTheRolesAndOverridesChosen()
    {
        var dialogs = Setup();
        var view = RenderView(RolesAndScopesPlacement.Menu);
        var open = OpenTheEntry(view);
        var dialog = TheDialog(dialogs);

        await dialog.InvokeAsync(() => dialog.FindComponent<RoleEditor>().Instance.SelectedChanged.InvokeAsync([Approver]));
        await dialog.InvokeAsync(() => dialog.FindComponent<ScopeOverrideEditor>().Instance.OverridesChanged.InvokeAsync(["data:write"]));
        await SaveAsync(dialog);
        await open;

        _management.Verify(x => x.SetMemberTenantRolesAsync(Acme, Bob, new[] { Approver }), Times.Once);
        _management.Verify(x => x.SetMemberScopeOverridesAsync(Acme, Bob, new[] { "data:write" }), Times.Once);
    }

    /// <summary>Only what changed is saved, so an unchanged editor writes no audit entry.</summary>
    [Fact]
    public async Task Saving_WithOnlyTheRolesChanged_LeavesTheOverridesAlone()
    {
        var dialogs = Setup();
        var view = RenderView(RolesAndScopesPlacement.Menu);
        var open = OpenTheEntry(view);
        var dialog = TheDialog(dialogs);

        await dialog.InvokeAsync(() => dialog.FindComponent<RoleEditor>().Instance.SelectedChanged.InvokeAsync([Approver]));
        await SaveAsync(dialog);
        await open;

        _management.Verify(x => x.SetMemberTenantRolesAsync(Acme, Bob, It.IsAny<string[]>()), Times.Once);
        _management.Verify(x => x.SetMemberScopeOverridesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()), Times.Never);
    }

    [Fact]
    public async Task Cancelling_SavesNothing()
    {
        var dialogs = Setup();
        var view = RenderView(RolesAndScopesPlacement.Menu);
        var open = OpenTheEntry(view);
        var dialog = TheDialog(dialogs);

        await dialog.InvokeAsync(() => dialog.FindComponent<RoleEditor>().Instance.SelectedChanged.InvokeAsync([Approver]));
        await CancelAsync(dialog);
        await open;

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindComponents<MemberRolesAndScopesDialog>()));
        _management.Verify(x => x.SetMemberTenantRolesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()), Times.Never);
        _management.Verify(x => x.SetMemberScopeOverridesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()), Times.Never);
    }

    [Fact]
    public async Task TheInheritedScopes_FollowTheRolesChosen()
    {
        var dialogs = Setup();
        var view = RenderView(RolesAndScopesPlacement.Menu);
        var open = OpenTheEntry(view);
        var dialog = TheDialog(dialogs);
        Assert.DoesNotContain("data:approve", dialog.FindComponent<ScopeOverrideEditor>().Instance.InheritedScopes);

        await dialog.InvokeAsync(() => dialog.FindComponent<RoleEditor>().Instance.SelectedChanged.InvokeAsync([Approver]));

        dialog.WaitForAssertion(() => Assert.Contains("data:approve", dialog.FindComponent<ScopeOverrideEditor>().Instance.InheritedScopes));
        await CancelAsync(dialog);
        await open;
    }

    // --- what the dialog closes with ---

    [Fact]
    public void AnEditorNotOffered_ChangesNothing()
        => Assert.Null(MemberRolesAndScopesChange.Of(false, ["a"], ["b"]));

    [Fact]
    public void TheSameValuesInAnotherOrder_AreNoChange()
        => Assert.Null(MemberRolesAndScopesChange.Of(true, ["a", "b"], ["b", "a"]));

    [Fact]
    public void ClearingEveryValue_IsAChange()
        => Assert.Equal([], MemberRolesAndScopesChange.Of(true, ["a"], []));
}
