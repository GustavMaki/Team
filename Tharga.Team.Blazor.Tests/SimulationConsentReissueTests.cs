using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Moq;
using Tharga.Team;
using Tharga.Team.Blazor.Features.Simulation;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// A caller who reaches a team only through consent, granted to an app role, keeps that team access while simulating, on
/// every path that issues their claims again.
/// </summary>
/// <remarks>
/// Every simulation drops the caller's app roles, and consent is resolved from those roles. A path that re-issues team
/// claims from the already simulated principal finds no role, so it finds no consent.
/// </remarks>
public class SimulationConsentReissueTests
{
    private const string TeamKey = "team-1";
    private const string OtherTeamKey = "team-2";
    private const string UserKey = "user-1";
    private const string TeamScope = "orders:read";

    private sealed record ConsentedTeam(string Key) : ITeam
    {
        public string Name => Key;
        public string Icon => null;
        public AccessLevel? ConsentAccessLevel => AccessLevel.Administrator;
        public string[] ConsentedRoles => [Roles.Developer];
    }

    private static async IAsyncEnumerable<ITeam> Teams(params ITeam[] teams)
    {
        foreach (var team in teams) yield return team;
        await Task.CompletedTask;
    }

    private static TeamMembershipClaimsBuilder Builder()
    {
        var teamService = new Mock<ITeamService>();
        teamService.Setup(x => x.GetTeamMemberAsync(TeamKey, UserKey)).ReturnsAsync((ITeamMember)null);
        teamService.Setup(x => x.GetConsentedTeamsAsync(It.IsAny<string[]>()))
            .Returns((string[] roles) => roles.Contains(Roles.Developer) ? Teams(new ConsentedTeam(TeamKey), new ConsentedTeam(OtherTeamKey)) : Teams());

        var userService = new Mock<IUserService>();
        userService.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(Mock.Of<IUser>(u => u.Key == UserKey));
        userService.Setup(x => x.GetCurrentUserAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<bool>())).ReturnsAsync(Mock.Of<IUser>(u => u.Key == UserKey));

        var registry = new ScopeRegistry();
        registry.Register(TeamScope, AccessLevel.Viewer);

        return new TeamMembershipClaimsBuilder(teamService.Object, userService.Object, Options.Create(new ThargaBlazorOptions()), registry);
    }

    private static async Task<ClaimsPrincipal> SignInInDemoAsync()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Cookie =
            $"{Constants.SelectedTeamKeyCookie}={TeamKey}; " +
            $"{AccessSimulationCookie.Name}={AccessSimulationCookie.Write(AccessSimulationTargets.FromDemo() with { TeamKey = TeamKey })}";

        var accessor = new Mock<IHttpContextAccessor>();
        accessor.SetupGet(x => x.HttpContext).Returns(httpContext);

        return await new TeamServerClaimsTransformation(accessor.Object, Builder()).TransformAsync(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, UserKey), new Claim(ClaimTypes.Role, Roles.Developer)], "Test")));
    }

    /// <summary>The self-check: the request path issues the consented access and drops the role.</summary>
    [Fact]
    public async Task TheRequest_IssuesTheConsentedAccess_AndDropsTheRole()
    {
        var principal = await SignInInDemoAsync();

        Assert.Equal(TeamKey, principal.FindFirst(TeamClaimTypes.TeamKey)?.Value);
        Assert.Contains(principal.FindAll(TeamClaimTypes.Scope), c => c.Value == TeamScope);
        Assert.DoesNotContain(principal.FindAll(ClaimTypes.Role), c => c.Value == Roles.Developer);
    }

    /// <summary>
    /// The bug: the revalidator rebuilt the claims from the simulated principal, found no role and so no consent, and the
    /// caller lost the team at the next interval.
    /// </summary>
    [Fact]
    public async Task TheRevalidator_KeepsTheConsentedAccess()
    {
        var principal = await SignInInDemoAsync();

        var refreshed = await new TeamClaimRevalidator(Builder()).TryRefreshAsync(principal) ?? principal;

        Assert.Equal(TeamKey, refreshed.FindFirst(TeamClaimTypes.TeamKey)?.Value);
        Assert.Contains(refreshed.FindAll(TeamClaimTypes.Scope), c => c.Value == TeamScope);
        Assert.DoesNotContain(refreshed.FindAll(ClaimTypes.Role), c => c.Value == Roles.Developer);
    }

    [Fact]
    public async Task TheRevalidator_ReportsNoChange_ForAnUnchangedSimulatedConsent()
        => Assert.Null(await new TeamClaimRevalidator(Builder()).TryRefreshAsync(await SignInInDemoAsync()));

    /// <summary>A simulation applies to its own team only, so a check against another team sees the caller's real roles.</summary>
    [Fact]
    public async Task ACheckAgainstAnotherTeam_SeesTheRolesTheSimulationRemoved()
    {
        var principal = await SignInInDemoAsync();

        Assert.True(await new TeamGrantService(Builder()).HasTeamScopeAsync(principal, TeamScope, OtherTeamKey));
    }

    // --- the record of a removed role ---

    [Fact]
    public async Task ARemovedRole_IsRecorded_AndAuthorizesNothing()
    {
        var principal = await SignInInDemoAsync();

        Assert.Contains(principal.FindAll(AccessSimulationFilter.RemovedRoleClaimType), c => c.Value == Roles.Developer);
        Assert.False(principal.IsInRole(Roles.Developer));
    }

    [Fact]
    public async Task RestoringRemovedRoles_PutsThemBackAsRoles_AndLeavesNoRecord()
    {
        var restored = AccessSimulationFilter.RestoreRemovedRoles(await SignInInDemoAsync());

        Assert.True(restored.IsInRole(Roles.Developer));
        Assert.Empty(restored.FindAll(AccessSimulationFilter.RemovedRoleClaimType));
    }

    [Fact]
    public void RestoringAPrincipalWithNothingRemoved_ReturnsTheSameInstance()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, Roles.Developer)], "Test"));

        Assert.Same(principal, AccessSimulationFilter.RestoreRemovedRoles(principal));
    }

    /// <summary>
    /// The record is read in one place. It names a role the caller holds, so a reader that authorized on it would undo the
    /// simulation; everything else goes through <see cref="AccessSimulationFilter.RestoreRemovedRoles"/>, which feeds
    /// claims issuance only.
    /// </summary>
    [Fact]
    public void TheRemovedRoleRecord_IsReadOnlyByTheFilter()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Tharga.Team.sln"))) root = root.Parent;
        Assert.NotNull(root);

        var readers = Directory.EnumerateFiles(root.FullName, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root.FullName, f))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(segment =>
                segment is "bin" or "obj" || segment.EndsWith(".Tests", StringComparison.Ordinal)))
            .Where(f => File.ReadAllText(Path.Combine(root.FullName, f)) is var text
                        && (text.Contains(nameof(AccessSimulationFilter.RemovedRoleClaimType)) || text.Contains(AccessSimulationFilter.RemovedRoleClaimType)))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.NotEmpty(Directory.EnumerateFiles(Path.Combine(root.FullName, "Tharga.Team.Blazor"), "*.cs", SearchOption.AllDirectories));
        Assert.Equal([nameof(AccessSimulationFilter) + ".cs"], readers);
    }
}
