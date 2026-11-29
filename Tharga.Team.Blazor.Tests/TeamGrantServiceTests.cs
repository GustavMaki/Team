using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Tharga.Team;
using Tharga.Team.Blazor.Framework;
using Tharga.Team.Service.Audit;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// Whether a caller holds a scope in a team, including one other than the team their claims were issued for (Tharga/Team#567). A hub authorising
/// a tab's join to its own team needs this: the request's claims follow the selected-team cookie, which every tab shares.
/// </summary>
public class TeamGrantServiceTests
{
    private const string Selected = "team-a";
    private const string Other = "team-b";
    private const string UserKey = "user-1";
    private const string Read = "data:read";
    private const string Write = "data:write";

    private readonly Mock<ITeamService> _teams = new();
    private readonly Mock<IUserService> _users = new();
    private readonly Mock<ITeamEntryGuard> _guard = new();
    private readonly ScopeRegistry _scopes = new();

    public TeamGrantServiceTests()
    {
        _scopes.Register(Read, AccessLevel.Viewer);
        _scopes.Register(Write, AccessLevel.Administrator);

        var user = Mock.Of<IUser>(u => u.Key == UserKey);
        _users.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user);
        _users.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<bool>())).ReturnsAsync(user);
        _teams.Setup(x => x.GetConsentedTeamsAsync(It.IsAny<string[]>())).Returns(AsyncEnumerable.Empty<ITeam>());
        _guard.Setup(x => x.CheckAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(TeamEntryDecision.Allow);
    }

    private TeamGrantService Service(bool withGuard = false)
    {
        var options = Options.Create(new ThargaBlazorOptions());
        var entry = withGuard
            ? new TeamEntryEvaluator(new TeamEntryCache(TimeProvider.System), options, _guard.Object, null,
                new CompositeAuditLogger([], Options.Create(new AuditOptions())), new AuditEntryFactory(null))
            : null;
        return new TeamGrantService(new TeamMembershipClaimsBuilder(_teams.Object, _users.Object, options, _scopes, entry: entry));
    }

    private static ClaimsPrincipal SignedIn(params Claim[] claims)
        => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice"), new Claim(ClaimTypes.NameIdentifier, UserKey), .. claims], "Test"));

    /// <summary>The claims the transformation issues for the selected team, as a hub's principal carries them.</summary>
    private static Claim[] IssuedFor(string team, AccessLevel level, params string[] scopes) =>
    [
        new(TeamClaimTypes.SelectedTeamKey, team),
        new(TeamClaimTypes.TeamKey, team),
        new(ClaimTypes.Role, Roles.TeamMember),
        new(ClaimTypes.Role, $"Team{level}"),
        new(TeamClaimTypes.AccessLevel, level.ToString()),
        new(TeamClaimTypes.MemberKey, "member-a"),
        .. scopes.Select(s => new Claim(TeamClaimTypes.Scope, s))
    ];

    private void MemberOf(string team, AccessLevel level, DateTime? suspendedAt = null)
        => _teams.Setup(x => x.GetTeamMemberAsync(team, UserKey)).ReturnsAsync(Mock.Of<ITeamMember>(m =>
            m.Key == "member-b" && m.AccessLevel == level && m.SuspendedAt == suspendedAt
            && m.TenantRoles == Array.Empty<string>() && m.ScopeOverrides == Array.Empty<string>()));

    private void Consents(string team, AccessLevel level, params string[] roles)
    {
        var consenting = Mock.Of<ITeam>(t => t.Key == team && t.ConsentedRoles == roles && t.ConsentAccessLevel == level);
        _teams.Setup(x => x.GetConsentedTeamsAsync(It.IsAny<string[]>()))
            .Returns<string[]>(asked => asked.Intersect(roles).Any() ? new[] { consenting }.ToAsyncEnumerable() : AsyncEnumerable.Empty<ITeam>());
    }

    // ---- the selected team: the claims as issued

    /// <summary>
    /// The member record says Administrator, the claims say Viewer: the claims win, as they do for <see cref="TeamScopeGate"/>. That is what keeps an
    /// access simulation in force, since a simulation narrows the issued claims and nothing else.
    /// </summary>
    [Fact]
    public async Task ForTheSelectedTeam_TheIssuedClaimsAnswer_NotTheMembership()
    {
        MemberOf(Selected, AccessLevel.Administrator);
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Viewer, Read));

        Assert.True(await Service().HasTeamScopeAsync(caller, Read, Selected));
        Assert.False(await Service().HasTeamScopeAsync(caller, Write, Selected));
        _teams.Verify(x => x.GetTeamMemberAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(Read, true)]
    [InlineData(Write, false)]
    public async Task ForTheSelectedTeam_ItAnswersAsTeamScopeGate(string scope, bool expected)
    {
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Viewer, Read));

        Assert.Equal(TeamScopeGate.HasTeamScope(caller, scope, Selected), await Service().HasTeamScopeAsync(caller, scope, Selected));
        Assert.Equal(expected, await Service().HasTeamScopeAsync(caller, scope, Selected));
    }

    // ---- another team: the same rule the claims are issued by

    [Fact]
    public async Task ForAnotherTeam_AMemberHoldsTheScopesOfTheirLevelThere()
    {
        MemberOf(Other, AccessLevel.Administrator);
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Viewer, Read));

        Assert.True(await Service().HasTeamScopeAsync(caller, Write, Other));
    }

    [Fact]
    public async Task ForAnotherTeam_AMemberDoesNotHoldWhatTheirLevelThereDoesNotGrant()
    {
        MemberOf(Other, AccessLevel.Viewer);
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Administrator, Read, Write));

        Assert.True(await Service().HasTeamScopeAsync(caller, Read, Other));
        Assert.False(await Service().HasTeamScopeAsync(caller, Write, Other));
    }

    [Fact]
    public async Task ForAnotherTeam_NotAMember_HoldsNothing()
    {
        _teams.Setup(x => x.GetTeamMemberAsync(Other, UserKey)).ReturnsAsync((ITeamMember)null);
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Administrator, Read, Write));

        Assert.False(await Service().HasTeamScopeAsync(caller, Read, Other));
    }

    [Fact]
    public async Task ForAnotherTeam_ASuspendedMember_HoldsNothing()
    {
        MemberOf(Other, AccessLevel.Administrator, suspendedAt: DateTime.UtcNow.AddDays(-1));
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Viewer, Read));

        Assert.False(await Service().HasTeamScopeAsync(caller, Read, Other));
    }

    /// <summary>With no team selected at all, there are no claims to answer from, and the team is resolved as any other.</summary>
    [Fact]
    public async Task WithNoTeamSelected_TheTeamIsResolved()
    {
        MemberOf(Other, AccessLevel.Viewer);

        Assert.True(await Service().HasTeamScopeAsync(SignedIn(), Read, Other));
    }

    [Fact]
    public async Task ForAnotherTeam_ConsentGrantsTheConsentedLevelsScopes()
    {
        _teams.Setup(x => x.GetTeamMemberAsync(Other, UserKey)).ReturnsAsync((ITeamMember)null);
        Consents(Other, AccessLevel.Viewer, "Support");
        var caller = SignedIn([.. IssuedFor(Selected, AccessLevel.Viewer), new Claim(ClaimTypes.Role, "Support")]);

        Assert.True(await Service().HasTeamScopeAsync(caller, Read, Other));
        Assert.False(await Service().HasTeamScopeAsync(caller, Write, Other));
    }

    /// <summary>
    /// <c>TeamAdministrator</c> on the caller was issued for the selected team. Consent matches any role claim, so it is taken off before another team
    /// is asked about, or membership of one team would count as a role towards the next.
    /// </summary>
    [Fact]
    public async Task ARoleIssuedForTheSelectedTeam_DoesNotCountAsConsentElsewhere()
    {
        _teams.Setup(x => x.GetTeamMemberAsync(Other, UserKey)).ReturnsAsync((ITeamMember)null);
        Consents(Other, AccessLevel.Administrator, "TeamAdministrator", Roles.TeamMember);
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Administrator, Read, Write));

        Assert.False(await Service().HasTeamScopeAsync(caller, Read, Other));
    }

    [Fact]
    public async Task ForAnotherTeam_TheEntryGuardIsAsked_AndARefusalHoldsNothing()
    {
        MemberOf(Other, AccessLevel.Administrator);
        _guard.Setup(x => x.CheckAsync(It.IsAny<ClaimsPrincipal>(), Other, It.IsAny<CancellationToken>())).ReturnsAsync(TeamEntryDecision.Deny("BankID required"));
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Viewer, Read));

        Assert.False(await Service(withGuard: true).HasTeamScopeAsync(caller, Read, Other));
    }

    [Fact]
    public async Task ForAnotherTeam_TheEntryGuardIsAskedAboutThatTeam_WithoutTheSelectedTeamsClaims()
    {
        MemberOf(Other, AccessLevel.Administrator);
        ClaimsPrincipal asked = null;
        _guard.Setup(x => x.CheckAsync(It.IsAny<ClaimsPrincipal>(), Other, It.IsAny<CancellationToken>()))
            .Callback<ClaimsPrincipal, string, CancellationToken>((p, _, _) => asked = p)
            .ReturnsAsync(TeamEntryDecision.Allow);
        var caller = SignedIn(IssuedFor(Selected, AccessLevel.Viewer, Read));

        Assert.True(await Service(withGuard: true).HasTeamScopeAsync(caller, Read, Other));
        Assert.NotNull(asked);
        Assert.DoesNotContain(asked.Claims, c => c.Value == Selected);
        Assert.DoesNotContain(asked.Claims, c => c.Type == ClaimTypes.Role && TeamRoleNames.IsTeamDerived(c.Value));
        Assert.Contains(asked.Claims, c => c.Type == ClaimTypes.NameIdentifier && c.Value == UserKey);
    }

    /// <summary>A hub join is not the caller doing anything; the request that opened the page has already counted.</summary>
    [Fact]
    public async Task ResolvingAnotherTeam_IsNotRecordedAsActivity()
    {
        MemberOf(Other, AccessLevel.Viewer);

        await Service().HasTeamScopeAsync(SignedIn(), Read, Other);

        _users.Verify(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>(), false), Times.Once);
        _users.Verify(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);
    }

    // ---- fails closed

    /// <summary>A key is bound to the team it was issued for; asked about any other it holds nothing, and nothing is looked up for it.</summary>
    [Fact]
    public async Task AnApiKey_HoldsNothingInAnotherTeam()
    {
        MemberOf(Other, AccessLevel.Administrator);
        var key = SignedIn([.. IssuedFor(Selected, AccessLevel.Administrator, Read), new Claim(TeamClaimTypes.ApiKeyId, "key-1")]);

        Assert.False(await Service().HasTeamScopeAsync(key, Read, Other));
        Assert.True(await Service().HasTeamScopeAsync(key, Read, Selected));
        _users.Verify(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task AnUnauthenticatedCaller_HoldsNothing()
    {
        MemberOf(Other, AccessLevel.Administrator);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserKey)]));

        Assert.False(await Service().HasTeamScopeAsync(anonymous, Read, Other));
        Assert.False(await Service().HasTeamScopeAsync(null, Read, Other));
    }

    [Theory]
    [InlineData(null, Other)]
    [InlineData("", Other)]
    [InlineData(Read, null)]
    [InlineData(Read, "")]
    public async Task AnEmptyScopeOrTeam_HoldsNothing(string scope, string team)
    {
        MemberOf(Other, AccessLevel.Administrator);

        Assert.False(await Service().HasTeamScopeAsync(SignedIn(), scope, team));
    }

    // ---- registration

    private static ServiceCollection BaseServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<AuthenticationStateProvider, ServerAuthenticationStateProvider>();
        services.AddScoped<IHostEnvironmentAuthenticationStateProvider>(sp => (ServerAuthenticationStateProvider)sp.GetRequiredService<AuthenticationStateProvider>());
        return services;
    }

    [Fact]
    public void AddThargaTeamBlazor_RegistersIt()
    {
        var services = BaseServices();
        services.AddThargaTeamBlazor(o => o.RegisterTeamService<StubTeamService, StubUserService>());

        using var scope = services.BuildServiceProvider(validateScopes: true).CreateScope();

        Assert.IsType<TeamGrantService>(scope.ServiceProvider.GetRequiredService<ITeamGrantService>());
    }

    [Fact]
    public void AHostsOwnImplementation_Wins()
    {
        var services = BaseServices();
        var own = Mock.Of<ITeamGrantService>();
        services.AddSingleton(own);
        services.AddThargaTeamBlazor(o => o.RegisterTeamService<StubTeamService, StubUserService>());

        using var scope = services.BuildServiceProvider().CreateScope();

        Assert.Same(own, scope.ServiceProvider.GetRequiredService<ITeamGrantService>());
    }
}
