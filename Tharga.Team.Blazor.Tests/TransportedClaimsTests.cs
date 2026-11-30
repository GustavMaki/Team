using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Tharga.Team;
using Tharga.Team.Blazor.Features.Simulation;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// A user sent through <see cref="TeamClaims.ForTransport"/> and issued its claims again on the server ends up with exactly
/// the claims an HTTP request gives it, and the transported claims stay small whatever the user holds (Tharga/Team#595).
/// </summary>
public class TransportedClaimsTests
{
    private const string TeamKey = "team-1";
    private const string UserKey = "user-1";
    private const string Developer = "Developer";
    private const string Editor = "Editor";
    private const int TeamScopeCount = 150;
    private const int SystemScopeCount = 40;
    private const int AzureSignalRTokenLimit = 4096;
    private const int TransportBudget = 2048;

    private static readonly string[] TeamScopes = [.. Enumerable.Range(0, TeamScopeCount).Select(i => $"feature{i:000}:manage")];
    private static readonly string[] SystemScopes = [.. Enumerable.Range(0, SystemScopeCount).Select(i => $"system.area{i:00}:manage")];

    private sealed record Member(string Key, AccessLevel? AccessLevel) : ITeamMember
    {
        public string Name => "Alice";
        public Invitation Invitation => null;
        public DateTime? LastSeen => null;
        public MembershipState? State => MembershipState.Member;
        public string[] TenantRoles => [];
        public string[] ScopeOverrides => [];
        public DateTime? SuspendedAt { get; init; }
    }

    private sealed record ConsentedTeam(string Key) : ITeam
    {
        public string Name => Key;
        public string Icon => null;
        public AccessLevel? ConsentAccessLevel => AccessLevel.Administrator;
        public string[] ConsentedRoles => [Developer];
    }

    private static async IAsyncEnumerable<ITeam> Teams(params ITeam[] teams)
    {
        foreach (var team in teams) yield return team;
        await Task.CompletedTask;
    }

    /// <summary>The store a case runs against: the member it holds, if any, and whether the team consents to developers.</summary>
    private sealed record Store(ITeamMember Member, bool Consents)
    {
        public Mock<ITeamService> Team { get; } = new();

        public IServiceProvider Services()
        {
            Team.Setup(x => x.GetTeamMemberAsync(TeamKey, UserKey)).ReturnsAsync(Member);
            Team.Setup(x => x.GetConsentedTeamsAsync(It.IsAny<string[]>()))
                .Returns((string[] roles) => Consents && roles.Contains(Developer) ? Teams(new ConsentedTeam(TeamKey)) : Teams());

            var users = new Mock<IUserService>();
            users.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(Mock.Of<IUser>(u => u.Key == UserKey));
            users.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<bool>())).ReturnsAsync(Mock.Of<IUser>(u => u.Key == UserKey));

            var roles = new TenantRoleRegistry();
            roles.Register(Editor, TeamScopes[0], TeamScopes[1]);

            var scopes = new ScopeRegistry();
            scopes.SetRoleRegistry(roles);
            foreach (var scope in TeamScopes) scopes.Register(scope, AccessLevel.Viewer);

            var system = new SystemRoleRegistry();
            system.Map(Developer, SystemScopes);

            return new ServiceCollection()
                .AddSingleton(new TeamMembershipClaimsBuilder(Team.Object, users.Object, Options.Create(new ThargaBlazorOptions()), scopes))
                .AddSingleton<ISystemRoleRegistry>(system)
                .BuildServiceProvider();
        }
    }

    private static Store Owner() => new(new Member("member-1", AccessLevel.Owner), Consents: false);

    private static (Store Store, AccessSimulation Simulation, bool SelectsTeam) Case(string name) => name switch
    {
        "member" => (Owner(), null, true),
        "consent" => (new Store(null, Consents: true), null, true),
        "suspended" => (new Store(new Member("member-1", AccessLevel.Owner) { SuspendedAt = DateTime.UtcNow }, Consents: false), null, true),
        "left" => (new Store(null, Consents: false), null, true),
        "no-team" => (Owner(), null, false),
        "demo" => (Owner(), AccessSimulationTargets.FromDemo(), true),
        "demo-by-consent" => (new Store(null, Consents: true), AccessSimulationTargets.FromDemo(), true),
        "level" => (Owner(), new AccessSimulation { Kind = AccessSimulationKind.AccessLevel, Label = "User", AccessLevel = AccessLevel.User }, true),
        "role" => (Owner(), new AccessSimulation { Kind = AccessSimulationKind.Role, Label = Editor, Roles = [Editor] }, true),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    private static ClaimsPrincipal SignedIn()
        => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, UserKey),
            new Claim(ClaimTypes.Name, "Alice Example"),
            new Claim(ClaimTypes.Email, "alice@example.com"),
            new Claim(ClaimTypes.Role, Developer),
            new Claim(TeamClaimTypes.SessionId, "session-1")
        ], "Cookies"));

    /// <summary>What an HTTP request issues: the claims transformation, with the cookies a browser sends.</summary>
    private static async Task<ClaimsPrincipal> OverHttpAsync(IServiceProvider services, AccessSimulation simulation, bool selectsTeam)
    {
        var cookies = new List<string>();
        if (selectsTeam) cookies.Add($"{Constants.SelectedTeamKeyCookie}={TeamKey}");
        if (simulation != null) cookies.Add($"{AccessSimulationCookie.Name}={AccessSimulationCookie.Write(simulation with { TeamKey = TeamKey })}");

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Cookie = string.Join("; ", cookies);
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.SetupGet(x => x.HttpContext).Returns(httpContext);

        var transformation = new TeamServerClaimsTransformation(
            accessor.Object, services.GetRequiredService<TeamMembershipClaimsBuilder>(), services.GetService<ISystemRoleRegistry>());
        return await transformation.TransformAsync(SignedIn());
    }

    /// <summary>What the app server sees on a connection: the transported claims, under the identity's authentication type.</summary>
    private static ClaimsPrincipal Transported(ClaimsPrincipal user)
        => new(new ClaimsIdentity(TeamClaims.ForTransport(user), user.Identity!.AuthenticationType));

    private static HashSet<string> Set(ClaimsPrincipal principal)
        => principal.Claims.Select(c => c.Type + "\0" + c.Value).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The size of an access token carrying <paramref name="claims"/>: a JSON payload with one property per claim type, an
    /// array where a type repeats, encoded as base64url. Header and signature are left out, which only flatters the raw case.
    /// </summary>
    private static int TokenLength(IEnumerable<Claim> claims)
    {
        var payload = claims.GroupBy(c => c.Type).ToDictionary(
            g => g.Key,
            g => g.Count() == 1 ? (object)g.Single().Value : g.Select(c => c.Value).ToArray());
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        return Convert.ToBase64String(json).TrimEnd('=').Length;
    }

    // --- the same claims as a request ---

    [Theory]
    [InlineData("member")]
    [InlineData("consent")]
    [InlineData("suspended")]
    [InlineData("left")]
    [InlineData("no-team")]
    [InlineData("demo")]
    [InlineData("demo-by-consent")]
    [InlineData("level")]
    [InlineData("role")]
    public async Task ARebuiltUser_HasTheClaimsARequestIssues(string name)
    {
        var (store, simulation, selectsTeam) = Case(name);
        var services = store.Services();
        var overHttp = await OverHttpAsync(services, simulation, selectsTeam);

        var rebuilt = await TransportedClaims.RebuildAsync(Transported(overHttp), services);

        Assert.Equal(Set(overHttp).Order(), Set(rebuilt).Order());
    }

    /// <summary>Nothing is shared but the store: a rebuild on another instance, with a provider of its own, gives the same claims.</summary>
    [Fact]
    public async Task ARebuildOnAnotherInstance_GivesTheSameClaims()
    {
        var (store, simulation, selectsTeam) = Case("demo-by-consent");
        var overHttp = await OverHttpAsync(store.Services(), simulation, selectsTeam);

        var elsewhere = await TransportedClaims.RebuildAsync(Transported(overHttp), store.Services());

        Assert.Equal(Set(overHttp).Order(), Set(elsewhere).Order());
    }

    [Fact]
    public async Task TheRebuiltUser_CarriesNoMarker()
    {
        var (store, _, _) = Case("member");
        var services = store.Services();

        var rebuilt = await TransportedClaims.RebuildAsync(Transported(await OverHttpAsync(services, null, true)), services);

        Assert.False(TeamClaims.IsTransported(rebuilt));
    }

    // --- small, whatever the user holds ---

    /// <summary>
    /// A maximal user: every team scope as Owner and every system scope through a role. The self-check first, that the raw
    /// claims really are past the limit, so the budget below is measured on a user that could not connect.
    /// </summary>
    [Fact]
    public async Task AMaximalUser_IsPastTheLimitRaw_AndWellUnderItTransported()
    {
        var (store, _, _) = Case("member");
        var overHttp = await OverHttpAsync(store.Services(), null, true);

        Assert.True(TokenLength(overHttp.Claims) > AzureSignalRTokenLimit, $"raw: {TokenLength(overHttp.Claims)}");
        Assert.True(TokenLength(TeamClaims.ForTransport(overHttp)) < TransportBudget, $"transported: {TokenLength(TeamClaims.ForTransport(overHttp))}");
    }

    [Theory]
    [InlineData("demo")]
    [InlineData("level")]
    [InlineData("role")]
    public async Task AMaximalUser_InASimulation_IsWellUnderTheLimitTransported(string name)
    {
        var (store, simulation, selectsTeam) = Case(name);
        var overHttp = await OverHttpAsync(store.Services(), simulation, selectsTeam);

        Assert.True(TokenLength(TeamClaims.ForTransport(overHttp)) < TransportBudget, $"transported: {TokenLength(TeamClaims.ForTransport(overHttp))}");
    }

    [Fact]
    public void AnAnonymousUser_IsSentAsItIs_WithNoMarker()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.Empty(TeamClaims.ForTransport(anonymous));
    }

    // --- costs nothing for a user that was not transported ---

    [Fact]
    public async Task AUserThatWasNotTransported_IsReturnedAsItIs_WithNoRead()
    {
        var (store, _, _) = Case("member");
        var services = store.Services();
        var user = SignedIn();
        store.Team.Invocations.Clear();

        Assert.Same(user, await TransportedClaims.RebuildAsync(user, services));
        Assert.Empty(store.Team.Invocations);
    }

    [Fact]
    public void AStateThatWasNotTransported_IsPassedOnAsTheSameTask()
    {
        var (store, _, _) = Case("member");
        var state = Task.FromResult(new AuthenticationState(SignedIn()));

        Assert.Same(state, TransportedClaims.WhenRebuilt(state, store.Services().GetRequiredService<IServiceScopeFactory>()));
    }

    // --- the circuit's providers issue them as the circuit receives its user ---

    [Fact]
    public async Task TheRevalidatingProvider_IssuesATransportedUsersClaims_AsTheCircuitReceivesIt()
    {
        var (store, simulation, selectsTeam) = Case("demo-by-consent");
        var services = store.Services();
        var overHttp = await OverHttpAsync(services, simulation, selectsTeam);
        using var provider = new TeamRevalidatingAuthenticationStateProvider(
            NullLoggerFactory.Instance, services.GetRequiredService<IServiceScopeFactory>(), Options.Create(new ThargaBlazorOptions()));

        ((IHostEnvironmentAuthenticationStateProvider)provider).SetAuthenticationState(Task.FromResult(new AuthenticationState(Transported(overHttp))));

        Assert.Equal(Set(overHttp).Order(), Set((await provider.GetAuthenticationStateAsync()).User).Order());
    }

    [Fact]
    public async Task TheProviderWithoutRevalidation_IssuesATransportedUsersClaims_AsTheCircuitReceivesIt()
    {
        var (store, simulation, selectsTeam) = Case("role");
        var services = store.Services();
        var overHttp = await OverHttpAsync(services, simulation, selectsTeam);
        var provider = new TeamServerAuthenticationStateProvider(services.GetRequiredService<IServiceScopeFactory>());

        ((IHostEnvironmentAuthenticationStateProvider)provider).SetAuthenticationState(Task.FromResult(new AuthenticationState(Transported(overHttp))));

        Assert.Equal(Set(overHttp).Order(), Set((await provider.GetAuthenticationStateAsync()).User).Order());
    }

    // --- a host hub reads its caller through ITeamHubUser ---

    private static Mock<HubCallerContext> HubContext(ClaimsPrincipal user)
    {
        var context = new Mock<HubCallerContext>();
        context.SetupGet(c => c.User).Returns(user);
        context.SetupGet(c => c.Items).Returns(new Dictionary<object, object>());
        return context;
    }

    [Fact]
    public async Task AHubCaller_IsIssuedItsClaimsOnce_AndKeepsThemForTheConnection()
    {
        var (store, _, _) = Case("consent");
        var services = store.Services();
        var overHttp = await OverHttpAsync(services, null, true);
        var context = HubContext(Transported(overHttp)).Object;
        var hubUser = new TeamHubUser(services);

        var first = await hubUser.GetAsync(context);
        store.Team.Invocations.Clear();
        var second = await hubUser.GetAsync(context);

        Assert.Equal(Set(overHttp).Order(), Set(first).Order());
        Assert.Same(first, second);
        Assert.Empty(store.Team.Invocations);
        Assert.True(TeamScopeGate.HasSystemScope(first, SystemScopes[0]));
    }

    [Fact]
    public async Task AHubCallerThatWasNotTransported_IsReturnedAsItIs()
    {
        var (store, _, _) = Case("member");
        var user = SignedIn();

        Assert.Same(user, await new TeamHubUser(store.Services()).GetAsync(HubContext(user).Object));
    }

    // --- and loud when nothing issued them ---

    private sealed class FixedAuthenticationStateProvider(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    [Fact]
    public async Task ATransportedUserReachingServiceAuthorization_FailsLoudly()
    {
        var (store, _, _) = Case("member");
        var overHttp = await OverHttpAsync(store.Services(), null, true);
        var accessor = new BlazorTeamPrincipalAccessor(Mock.Of<IHttpContextAccessor>(), new FixedAuthenticationStateProvider(Transported(overHttp)));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await accessor.GetCurrentAsync());

        Assert.Contains(nameof(TeamClaims.ForTransport), error.Message);
    }
}
