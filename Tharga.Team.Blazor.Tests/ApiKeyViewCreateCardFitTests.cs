using System.Security.Claims;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Radzen;
using Tharga.Team.Blazor.Features.Api;
using Tharga.Team.Blazor.Features.Team;
using Tharga.Team.Blazor.Framework;
using Tharga.Team.Service;
using L = Tharga.Team.Blazor.Framework.ApiKeyCreateCardLayout;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// <c>ApiKeyView</c>'s create card never scrolls sideways: it leaves out the Scopes editor, then the Roles editor, then wraps (Tharga/Team#581).
/// </summary>
/// <remarks>
/// Layout itself cannot be measured here; these pin what the browser is handed. The widths and thresholds are in <see cref="ApiKeyCreateCardLayoutTests"/>.
/// </remarks>
public class ApiKeyViewCreateCardFitTests : BunitContext
{
    private const string Team = "team-1";

    private IRenderedComponent<ApiKeyView> RenderView(bool showScopeOverrides)
    {
        var team = new Mock<ITeam>();
        team.SetupGet(x => x.Key).Returns(Team);
        team.SetupGet(x => x.Name).Returns("Acme");
        var teamState = new Mock<ITeamStateService>();
        teamState.Setup(x => x.GetSelectedTeamAsync()).ReturnsAsync(team.Object);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, "alice"),
            new Claim(TeamClaimTypes.TeamKey, Team),
            new Claim(TeamClaimTypes.MemberKey, "member-1"),
            new Claim(TeamClaimTypes.AccessLevel, nameof(AccessLevel.Administrator)),
            new Claim(TeamClaimTypes.Scope, ApiKeyScopes.Manage)
        ], "circuit"));
        var auth = new Mock<AuthenticationStateProvider>();
        auth.Setup(x => x.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(principal));

        var store = new Mock<IApiKeyAdministrationService>();
        store.Setup(x => x.GetKeysAsync(Team)).Returns(Empty);
        var http = new Mock<IHttpContextAccessor>();
        var options = Options.Create(new ApiKeyOptions { AdvancedMode = true });

        var scopes = new ScopeRegistry();
        scopes.Register("data:read", AccessLevel.Viewer);

        Services.AddSingleton(teamState.Object);
        Services.AddSingleton(auth.Object);
        Services.AddSingleton<IApiKeyManagementService>(new ApiKeyManagementService(store.Object, http.Object, options,
            principalAccessor: new BlazorTeamPrincipalAccessor(http.Object, auth.Object)));
        Services.AddSingleton<IScopeRegistry>(scopes);
        Services.AddSingleton(Options.Create(new ThargaBlazorOptions()));
        Services.AddSingleton(options);
        Services.AddSingleton<IThargaTextProvider, DefaultThargaTextProvider>();
        Services.AddRadzenComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));

        var view = Render<ApiKeyView>(p => p.Add(x => x.ShowScopeOverrides, showScopeOverrides));
        view.WaitForAssertion(() => Assert.NotEmpty(view.FindAll($".{L.Block}")));
        return view;
    }

    private static async IAsyncEnumerable<IApiKey> Empty()
    {
        await Task.CompletedTask;
        yield break;
    }

    private static string Rules(IRenderedComponent<ApiKeyView> view)
        => string.Concat(view.FindAll("style").Select(x => x.TextContent).Where(x => x.Contains(L.Block)));

    [Fact]
    public void WithTheScopesEditor_TheCardCarriesTheRulesThatLeaveItOut()
    {
        var view = RenderView(showScopeOverrides: true);

        var card = view.Find($".{L.Block}");
        var fit = L.For(roles: false, scopes: true, expiryDate: false, personal: true);
        Assert.Contains(fit.Modifier, card.ClassList);
        Assert.Equal(fit.Rules(), Rules(view));
        Assert.Single(view.FindAll($".{L.ScopesField}"));
    }

    [Fact]
    public void WithTheScopesEditor_TheHintNamesTheRowMenuAction()
    {
        var view = RenderView(showScopeOverrides: true);

        var hint = view.Find($".{L.ScopesHint}");
        Assert.Equal("Scopes can be set once the key is created: Edit roles & scopes in its menu.", hint.TextContent.Trim());
        Assert.Empty(view.FindAll($".{L.RolesHint}"));
    }

    /// <summary>Nothing can be left out, so there are no rules and no hint; the fields still wrap.</summary>
    [Fact]
    public void WithNeitherEditor_ThereAreNoRulesAndNoHint()
    {
        var view = RenderView(showScopeOverrides: false);

        Assert.Equal("", Rules(view));
        Assert.Empty(view.FindAll($".{L.ScopesHint}"));
        Assert.Empty(view.FindAll($".{L.RolesHint}"));
    }

    /// <summary>The safety net: if a width estimate is off, the fields wrap rather than scroll.</summary>
    [Fact]
    public void TheRow_Wraps()
    {
        var markup = File.ReadAllText(ViewPath());

        var row = markup.Split('\n').Single(x => x.Contains($"{nameof(ApiKeyCreateCardLayout)}.{nameof(L.Row)}"));
        Assert.Contains("Wrap=\"FlexWrap.Wrap\"", row);
    }

    private static string ViewPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Tharga.Team.Blazor")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "Tharga.Team.Blazor", "Features", "Api", "ApiKeyView.razor");
    }
}
