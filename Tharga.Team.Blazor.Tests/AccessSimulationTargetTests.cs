using System.Security.Claims;
using Moq;
using Tharga.Team;
using Tharga.Team.Blazor.Features.Simulation;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// The simulation cookie records the target (level, roles, and the scopes named beyond them), not its resolved scopes, and
/// the claims path resolves it back to the same set (Tharga/Team#596).
/// </summary>
/// <remarks>
/// A resolved set grew with how far a role expands. Stamped onto the principal as a claim it was copied into every
/// transport token, so a demo by a caller with a large role pushed an Azure SignalR access token past its 4 KB limit.
/// </remarks>
public class AccessSimulationTargetTests
{
    private const string TeamKey = "team-1";
    private const string Read = "orders:read";
    private const string Write = "orders:write";
    private const string Billing = "billing:manage";
    private const string Publish = "content:publish";
    private const string Export = "reports:export";
    private const string AuditView = "audit:view";
    private const string Editor = "Editor";
    private const string Auditor = "Auditor";

    private static (AccessSimulationResolver Resolver, Mock<ITeamService> Team) Build(int extraEditorScopes = 0)
    {
        var roles = new TenantRoleRegistry();
        roles.Register(Editor, [Write, Publish, .. Enumerable.Range(0, extraEditorScopes).Select(i => $"editor{i:000}:use")]);

        var registry = new ScopeRegistry();
        registry.SetRoleRegistry(roles);
        registry.Register(Read, AccessLevel.Viewer);
        registry.Register(Write, AccessLevel.User);
        registry.Register(Billing, AccessLevel.Owner);
        registry.RegisterGrantOnly(Publish);
        registry.RegisterGrantOnly(Export);
        registry.RegisterGrantOnly(AuditView);

        var team = new Mock<ITeamService>();
        team.Setup(t => t.GetTeamCustomRolesAsync(TeamKey))
            .ReturnsAsync((IReadOnlyList<TenantRoleDefinition>)[new TenantRoleDefinition(Auditor, [AuditView])]);

        var tenantRoles = new TenantRoleService(team.Object, registry, roles);
        return (new AccessSimulationResolver(new TeamGrantResolver(team.Object, registry, tenantRoles)), team);
    }

    private static AccessSimulation Target(string kind) => kind switch
    {
        "level" => AccessSimulationTargets.FromAccessLevel(AccessLevel.User, [Read, Write]),
        "role" => AccessSimulationTargets.FromRole(Editor, [Write, Publish]),
        "scopes" => AccessSimulationTargets.FromScopes([Read, Export]),
        "user" => AccessSimulationTargets.FromUser("Bob", AccessLevel.Viewer, [Read, Export]),
        "composed" => new AccessSimulation
        {
            Kind = AccessSimulationKind.Composed,
            Label = "Viewer + Editor + Auditor + 1 scope",
            AccessLevel = AccessLevel.Viewer,
            Roles = [Editor, Auditor],
            Scopes = [Read, Write, Publish, AuditView, Export]
        },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static AccessSimulation ThroughTheCookie(AccessSimulation simulation)
        => AccessSimulationCookie.Read(AccessSimulationCookie.Write(simulation));

    // --- the cookie holds the target ---

    [Fact]
    public async Task ADemoCookie_DoesNotGrowWithTheScopesTheCallerHolds()
    {
        var (resolver, _) = Build();

        var few = await resolver.CompactAsync(AccessSimulationTargets.FromDemo() with { TeamKey = TeamKey, Scopes = [Read] }, TeamKey);
        var many = await resolver.CompactAsync(
            AccessSimulationTargets.FromDemo() with { TeamKey = TeamKey, Scopes = [.. Enumerable.Range(0, 200).Select(i => $"feature{i:000}:read")] },
            TeamKey);

        Assert.Equal(AccessSimulationCookie.Write(few).Length, AccessSimulationCookie.Write(many).Length);
    }

    [Fact]
    public void ADemosScopes_AreNeverWritten_EvenWhenPassed()
        => Assert.Empty(ThroughTheCookie(AccessSimulationTargets.FromDemo() with { Scopes = [Read, Write] }).Scopes);

    [Fact]
    public async Task ARoleCookie_DoesNotGrowWithHowFarTheRoleExpands()
    {
        var (small, _) = Build();
        var (large, _) = Build(extraEditorScopes: 150);

        var fromSmall = await small.CompactAsync(AccessSimulationTargets.FromRole(Editor, [Write, Publish]), TeamKey);
        var fromLarge = await large.CompactAsync(
            AccessSimulationTargets.FromRole(Editor, [Write, Publish, .. Enumerable.Range(0, 150).Select(i => $"editor{i:000}:use")]),
            TeamKey);

        Assert.Equal(AccessSimulationCookie.Write(fromSmall).Length, AccessSimulationCookie.Write(fromLarge).Length);
        Assert.Equal([Editor], fromLarge.Roles);
        Assert.Empty(fromLarge.Scopes);
    }

    [Fact]
    public async Task AComposedTarget_KeepsOnlyTheScopesNamedBeyondItsLevelAndRoles()
    {
        var (resolver, _) = Build();

        var compact = await resolver.CompactAsync(Target("composed"), TeamKey);

        Assert.Equal([Export], compact.Scopes);
        Assert.Equal([Editor, Auditor], compact.Roles);
        Assert.Equal(AccessLevel.Viewer, compact.AccessLevel);
    }

    [Fact]
    public void ALongLabel_IsCut()
        => Assert.Equal(
            AccessSimulationCookie.MaxLabelLength,
            ThroughTheCookie(AccessSimulationTargets.FromScopes([Read]) with { Label = new string('x', 500) }).Label.Length);

    // --- and resolves back to the same set ---

    [Theory]
    [InlineData("level")]
    [InlineData("role")]
    [InlineData("scopes")]
    [InlineData("user")]
    [InlineData("composed")]
    public async Task TheCompactForm_ResolvesBackToTheFullTarget(string kind)
    {
        var (resolver, _) = Build();
        var simulation = Target(kind);

        var resolved = await resolver.ResolveAsync(ThroughTheCookie(await resolver.CompactAsync(simulation, TeamKey)), TeamKey);

        Assert.Equal(simulation.Scopes.Order(), resolved.Scopes.Order());
    }

    /// <summary>
    /// A cookie written before targets were stored carried the full resolved list and no roles. Resolution is idempotent,
    /// so it keeps working unchanged.
    /// </summary>
    [Theory]
    [InlineData("level")]
    [InlineData("role")]
    [InlineData("scopes")]
    [InlineData("user")]
    [InlineData("composed")]
    public async Task ACookieWrittenBeforeTheChange_ResolvesToWhatItListed(string kind)
    {
        var (resolver, _) = Build();
        var old = Target(kind) with { Roles = [] };

        var resolved = await resolver.ResolveAsync(ThroughTheCookie(old), TeamKey);

        Assert.Equal(old.Scopes.Order(), resolved.Scopes.Order());
    }

    [Fact]
    public async Task ATargetWithNoLevel_ComposesAsCustom_FromItsRolesAlone()
    {
        var (resolver, _) = Build();

        var resolved = await resolver.ResolveAsync(new AccessSimulation { Kind = AccessSimulationKind.Role, Label = Editor, Roles = [Editor] }, TeamKey);

        Assert.Equal([Publish, Write], resolved.Scopes.Order());
        Assert.Null(resolved.AccessLevel);
    }

    [Fact]
    public async Task ADemo_ResolvesToItself()
    {
        var (resolver, _) = Build();
        var demo = AccessSimulationTargets.FromDemo();

        Assert.Same(demo, await resolver.ResolveAsync(demo, TeamKey));
    }

    // --- still only ever removes ---

    [Fact]
    public async Task ATargetNamingMoreThanTheCallerHolds_CannotAddAnything()
    {
        var (resolver, _) = Build();
        var forged = new AccessSimulation
        {
            Kind = AccessSimulationKind.Composed,
            Label = "forged",
            AccessLevel = AccessLevel.Owner,
            Roles = [Editor, Auditor],
            Scopes = [Export]
        };
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(TeamClaimTypes.Scope, Read)], "Test"));

        AccessSimulationFilter.Apply(caller, await resolver.ResolveAsync(ThroughTheCookie(forged), TeamKey));

        Assert.Equal([Read], caller.FindAll(TeamClaimTypes.Scope).Select(c => c.Value));
    }

    [Fact]
    public void ADemo_KeepsEveryTeamScope_WithNoListToCompareAgainst()
    {
        var caller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(TeamClaimTypes.Scope, Read), new Claim(TeamClaimTypes.Scope, Write), new Claim(TeamClaimTypes.SystemScope, Billing)], "Test"));

        AccessSimulationFilter.Apply(caller, ThroughTheCookie(AccessSimulationTargets.FromDemo()));

        Assert.Equal([Read, Write], caller.FindAll(TeamClaimTypes.Scope).Select(c => c.Value).Order());
        Assert.Empty(caller.FindAll(TeamClaimTypes.SystemScope));
    }

    // --- and costs no reads it does not need ---

    [Fact]
    public async Task ATargetNamingNoRoles_ReadsNoCustomRoles()
    {
        var (resolver, team) = Build();

        await resolver.ResolveAsync(Target("user"), TeamKey);
        await resolver.CompactAsync(Target("user"), TeamKey);

        team.Verify(t => t.GetTeamCustomRolesAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ADemo_ReadsNothing()
    {
        var (resolver, team) = Build();

        await resolver.ResolveAsync(AccessSimulationTargets.FromDemo(), TeamKey);
        await resolver.CompactAsync(AccessSimulationTargets.FromDemo(), TeamKey);

        team.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ATargetNamingRoles_ReadsTheTeamsCustomRolesOnce()
    {
        var (resolver, team) = Build();

        await resolver.ResolveAsync(Target("composed"), TeamKey);

        team.Verify(t => t.GetTeamCustomRolesAsync(TeamKey), Times.Once);
    }
}
