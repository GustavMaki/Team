using System.Security.Claims;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Radzen;
using Tharga.Team.Blazor.Features.User;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// The users list reads how the users it shows sign in, whatever brought them into view (Tharga/Team#594): the first page, the grid's own paging,
/// sorting and filtering, and the details panel of one user.
/// </summary>
/// <remarks>
/// The grid pages, sorts and filters by itself, which redrew only the grid, so the list never rendered and the rows that came into view kept
/// their spinners. These tests drive the grid's own controls, as a person does, and watch which users are read.
/// </remarks>
public class UsersListViewSignInPagingTests : BunitContext
{
    private static readonly DirectoryUserIdentity Broker = new("federated", "https://broker.example/", "sub");
    private static readonly DirectoryUserIdentity Mail = new("emailAddress", "example.com", "anna@example.com");

    private sealed record TestUser(string Key, string Identity, string EMail, string Name, string DirectoryId) : IUser;

    private readonly Mock<IUserManagementService> _management = new();
    private readonly List<string[]> _calls = [];

    private IRenderedComponent<UsersListView<ITeamMember>> RenderList(int users = 25, string focusUserKey = null)
    {
        _management
            .Setup(x => x.GetSignInIdentitiesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns((IEnumerable<string> keys, CancellationToken _) =>
            {
                var asked = keys.ToArray();
                lock (_calls) _calls.Add(asked);
                return Task.FromResult<UserSignInIdentities[]>([.. asked.Select(x => new UserSignInIdentities(x, int.Parse(x[^3..]) % 2 == 0 ? [Broker, Mail] : [Mail]))]);
            });

        var all = Enumerable.Range(1, users)
            .Select(x => new TestUser($"user-{x:000}", $"id-{x}", $"user{x}@example.com", $"User {x:000}", $"dir-{x:000}"))
            .Cast<IUser>()
            .ToArray();

        var userService = new Mock<IUserService>();
        userService.Setup(x => x.GetAsync()).Returns(all.ToAsyncEnumerable());
        userService.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(all[0]);

        var teams = new Mock<ITeamDirectoryService>();
        teams.Setup(x => x.GetTeamsAsync<ITeamMember>()).Returns(AsyncEnumerable.Empty<ITeam<ITeamMember>>());
        var oversight = new Mock<ITeamOversightService>();
        oversight.Setup(x => x.GetAllTeamsAsync<ITeamMember>()).Returns(AsyncEnumerable.Empty<ITeam<ITeamMember>>());

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(TeamClaimTypes.SystemScope, SystemUserScopes.Manage)], "Test"));
        var auth = new Mock<AuthenticationStateProvider>();
        auth.Setup(x => x.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(principal));

        var directory = new Mock<IUserDirectoryService>();
        directory.SetupGet(x => x.IsConfigured).Returns(true);

        Services.AddSingleton(userService.Object);
        Services.AddSingleton(teams.Object);
        Services.AddSingleton(oversight.Object);
        Services.AddSingleton(_management.Object);
        Services.AddSingleton(auth.Object);
        Services.AddSingleton(directory.Object);
        Services.AddSingleton(Mock.Of<IUserIdentityDirectory>());
        Services.AddSingleton(new SignInMethodOptions().Add(x => x.Issuer == "https://broker.example/" ? new SignInMethod("e-ID") : null));
        Services.AddSingleton(new IconSettings());
        Services.AddSingleton(Mock.Of<IIconResolver>());
        Services.AddSingleton<IThargaTextProvider, DefaultThargaTextProvider>();
        Services.AddRadzenComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;

        var view = Render<UsersListView<ITeamMember>>(p => p.Add(x => x.FocusUserKey, focusUserKey));
        view.WaitForAssertion(() => Assert.NotNull(view.Find("table")));

        return view;
    }

    private static string[] Keys(int from, int to) => [.. Enumerable.Range(from, to - from + 1).Select(x => $"user-{x:000}")];

    private string[] Read
    {
        get { lock (_calls) return [.. _calls.SelectMany(x => x)]; }
    }

    private static string[] ShownKeys(IRenderedComponent<UsersListView<ITeamMember>> view)
        => [.. view.FindAll("tr.rz-data-row [data-signin-of]").Select(x => x.GetAttribute("data-signin-of"))];

    private static string SignInOf(IRenderedComponent<UsersListView<ITeamMember>> view, string key)
        => view.Find($"tr.rz-data-row [data-signin-of='{key}']").TextContent.Trim();

    /// <summary>The element under <paramref name="element"/> (or itself) that handles a click, as bUnit renders a handler.</summary>
    private static IElement Clickable(IElement element)
        => element.HasAttribute("blazor:onclick") ? element : element.QuerySelectorAll("*").First(x => x.HasAttribute("blazor:onclick"));

    private static IElement NameHeader(IRenderedComponent<UsersListView<ITeamMember>> view)
        => Clickable(view.FindAll("thead th").First(x => x.TextContent.Contains("Name")));

    [Fact]
    public void TheFirstPage_IsRead_InOneCall()
    {
        var view = RenderList();

        view.WaitForAssertion(() => Assert.Equal(Keys(1, 10), Read.Order()));
        Assert.Single(_calls);
        view.WaitForAssertion(() => Assert.Equal("Email", SignInOf(view, "user-001")));
    }

    [Fact]
    public void MovingToTheNextPage_ReadsThatPagesUsers()
    {
        var view = RenderList();
        view.WaitForAssertion(() => Assert.Equal(10, Read.Length));

        view.Find(".rz-pager-next").Click();

        view.WaitForAssertion(() => Assert.Equal(Keys(11, 20), ShownKeys(view)));
        view.WaitForAssertion(() => Assert.Equal(Keys(1, 20), Read.Order()));
        view.WaitForAssertion(() => Assert.Equal(["e-ID", "Email"], view.FindAll("tr.rz-data-row [data-signin-of='user-012'] .rz-badge").Select(x => x.TextContent.Trim())));
        Assert.Empty(view.FindAll("tr.rz-data-row .rz-progressbar-circular"));
    }

    [Fact]
    public void SortingSoOtherUsersShow_ReadsThem_AndOnlyThem()
    {
        var view = RenderList();
        view.WaitForAssertion(() => Assert.Equal(10, Read.Length));

        NameHeader(view).Click();
        NameHeader(view).Click();

        view.WaitForAssertion(() => Assert.Equal(Keys(16, 25).Reverse(), ShownKeys(view)));
        view.WaitForAssertion(() => Assert.Equal([.. Keys(1, 10), .. Keys(16, 25)], Read.Order()));
        Assert.Equal(Read.Length, Read.Distinct().Count());
    }

    [Fact]
    public void FilteringSoOtherUsersShow_ReadsThem()
    {
        var view = RenderList();
        view.WaitForAssertion(() => Assert.Equal(10, Read.Length));

        view.FindAll("thead input").First().Change("User 02");

        view.WaitForAssertion(() => Assert.Equal(Keys(20, 25), ShownKeys(view)));
        view.WaitForAssertion(() => Assert.Superset(Keys(20, 25).ToHashSet(), Read.ToHashSet()));
        Assert.Equal(Read.Length, Read.Distinct().Count());
    }

    [Fact]
    public void TheDetailsOfAUserTheListAlreadyRead_ShowHowTheySignIn_WithoutReadingAgain()
    {
        var view = RenderList();
        view.WaitForAssertion(() => Assert.Equal(10, Read.Length));

        view.FindAll("tr.rz-data-row")[1].QuerySelectorAll("button").First(x => x.TextContent.Contains("View")).Click();

        view.WaitForAssertion(() => Assert.Contains("e-ID", view.Find("[data-details-signin='user-002']").TextContent));
        Assert.Equal(10, Read.Length);
    }

    /// <summary>A user opened from elsewhere (<c>FocusUserKey</c>) who is not on the page shown is read for the details panel, once.</summary>
    [Fact]
    public void TheDetailsOfAUserNotOnThePage_ReadThatUser_Once()
    {
        var view = RenderList(focusUserKey: "user-024");

        view.WaitForAssertion(() => Assert.Contains("e-ID", view.Find("[data-details-signin='user-024']").TextContent));
        Assert.Single(Read, x => x == "user-024");
        Assert.DoesNotContain("user-024", ShownKeys(view));
    }
}
