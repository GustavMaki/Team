using Bunit;
using Bunit.TestDoubles;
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
/// A team the host's guard answered with a step-up, rendered (Tharga/Team#602): the selector shows it as the selected team with the host's badge, while a
/// deny keeps today's "no team selected", and the words are looked up in the viewer's language where they are shown.
/// </summary>
/// <remarks>Teams are made up; none is built into the package.</remarks>
public class TeamEntryStepUpRenderTests : BunitContext
{
    private static readonly DefaultTeamEntity Acme = new() { Key = "acme", Name = "Acme", Members = [] };
    private static readonly DefaultTeamEntity Globex = new() { Key = "globex", Name = "Globex", Members = [] };

    private const string StepUpUrl = "https://id.example/step-up?return={returnUrl}";

    private readonly Mock<ITeamEntryService> _entry = new();
    private readonly ThargaBlazorOptions _options = new();

    [Fact]
    public void ATeamWaitingForAStepUp_IsShownAsTheSelection_WithTheHostsBadge_AndTheOtherTeamsStayInTheList()
    {
        RefusedWith(TeamEntryDecision.StepUp(StepUpUrl, "This organisation requires BankID.", "BankID required"));

        var selector = RenderSelector([Acme, Globex]);

        var picker = selector.FindComponent<RadzenDropDown<ITeam>>().Instance;
        Assert.Equal("acme", picker.Value?.Key);
        Assert.Equal(2, ((IEnumerable<ITeam>)picker.Data).Count());
        var badge = selector.Find("[data-team-entry-badge]");
        Assert.Contains("BankID required", badge.TextContent);
        Assert.Equal("This organisation requires BankID.", badge.GetAttribute("title"));
    }

    [Fact]
    public void TheOnlyTeam_WaitingForAStepUp_IsShownByName_WithTheBadge_RatherThanAPickerOfOne()
    {
        RefusedWith(TeamEntryDecision.StepUp(StepUpUrl, "This organisation requires BankID.", "BankID required"));

        var selector = RenderSelector([Acme]);

        Assert.Empty(selector.FindComponents<RadzenDropDown<ITeam>>());
        Assert.Contains("Acme", selector.Markup);
        Assert.Contains("BankID required", selector.Find("[data-team-entry-badge]").TextContent);
    }

    [Fact]
    public void ADeny_IsNeverShownAsTheSelection_AndTheBadgeSaysNotAllowed_AsBefore()
    {
        RefusedWith(TeamEntryDecision.Deny("Contract ended."));

        var selector = RenderSelector([Acme, Globex]);

        Assert.Null(selector.FindComponent<RadzenDropDown<ITeam>>().Instance.Value);
        Assert.Contains(TeamEntryText.Badge.Default, selector.Find("[data-team-entry-badge]").TextContent);
    }

    [Fact]
    public void WithShowStepUpTeamAsSelectedOff_NoTeamIsShownSelected_AsBefore()
    {
        _options.TeamEntry.ShowStepUpTeamAsSelected = false;
        RefusedWith(TeamEntryDecision.StepUp(StepUpUrl, "This organisation requires BankID."));

        var selector = RenderSelector([Acme, Globex]);

        Assert.Null(selector.FindComponent<RadzenDropDown<ITeam>>().Instance.Value);
        Assert.Contains(TeamEntryText.Badge.Default, selector.Find("[data-team-entry-badge]").TextContent);
    }

    [Fact]
    public void TheBadgeAndReason_GivenAsKeys_ReadInTheViewersLanguage()
    {
        RefusedWith(TeamEntryDecision.StepUp(StepUpUrl, "This organisation requires BankID.", "BankID required") with { BadgeKey = "host.bankid.badge", ReasonKey = "host.bankid.reason" });

        var selector = RenderSelector([Acme, Globex], new Translating(new() { ["host.bankid.badge"] = "BankID krävs", ["host.bankid.reason"] = "Organisationen kräver BankID." }));

        var badge = selector.Find("[data-team-entry-badge]");
        Assert.Contains("BankID krävs", badge.TextContent);
        Assert.Equal("Organisationen kräver BankID.", badge.GetAttribute("title"));
    }

    [Fact]
    public void TheNotice_ShowsTheReasonGivenAsAKey_InTheViewersLanguage()
    {
        RefusedWith(TeamEntryDecision.StepUp(StepUpUrl, "This organisation requires BankID.") with { ReasonKey = "host.bankid.reason" });
        Services.AddSingleton<IThargaTextProvider>(new Translating(new() { ["host.bankid.reason"] = "Organisationen kräver BankID." }));
        Services.AddSingleton(_entry.Object);
        Services.AddRadzenComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;

        var notice = Render<TeamEntryNotice>();

        Assert.Equal("Organisationen kräver BankID.", notice.Find("[data-team-entry-reason]").TextContent.Trim());
    }

    [Fact]
    public void TheNotice_FollowsARefusalThatChanges_WhileItsWordsAreLookedUp()
    {
        var lookup = new TaskCompletionSource();
        RefusedWith(TeamEntryDecision.StepUp(StepUpUrl, "This organisation requires BankID.") with { ReasonKey = "host.bankid.reason" });
        Services.AddSingleton<IThargaTextProvider>(new Waiting(lookup.Task, "host.bankid.reason"));
        Services.AddSingleton(_entry.Object);
        Services.AddRadzenComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;

        var notice = Render<TeamEntryNotice>();
        TheRefusalIsCleared();
        lookup.SetResult();

        notice.WaitForAssertion(() => Assert.Empty(notice.FindAll("[data-team-entry-notice]")));
    }

    [Fact]
    public void TheSelector_FollowsARefusalThatChanges_WhileItsWordsAreLookedUp()
    {
        var lookup = new TaskCompletionSource();
        RefusedWith(TeamEntryDecision.StepUp(StepUpUrl, "This organisation requires BankID.", "BankID required") with { BadgeKey = "host.bankid.badge" });

        var selector = RenderSelector([Acme, Globex], new Waiting(lookup.Task, "host.bankid.badge"));
        TheRefusalIsCleared();
        lookup.SetResult();

        selector.WaitForAssertion(() =>
        {
            Assert.Empty(selector.FindAll("[data-team-entry-badge]"));
            Assert.Null(selector.FindComponent<RadzenDropDown<ITeam>>().Instance.Value);
        });
    }

    /// <summary>The caller entered a team, which clears the refusal, as <see cref="ITeamEntryService"/> raises it.</summary>
    private void TheRefusalIsCleared()
    {
        _entry.SetupGet(x => x.Refusal).Returns((TeamEntryRefusal)null);
        _entry.Raise(x => x.RefusalChanged += null, _entry.Object, (TeamEntryRefusal)null);
    }

    /// <summary>A text provider whose lookup of one key waits until <paramref name="until"/> completes, as a slow content source would.</summary>
    private sealed class Waiting(Task until, string key) : IThargaTextProvider
    {
        public async Task<string> GetAsync(TextKey textKey)
        {
            if (textKey.Key == key) await until;
            return textKey.Default;
        }
    }

    private void RefusedWith(TeamEntryDecision decision) => _entry.SetupGet(x => x.Refusal).Returns(new TeamEntryRefusal("acme", decision));

    private IRenderedComponent<TeamSelector> RenderSelector(ITeam[] teams, IThargaTextProvider texts = null)
    {
        var directory = new Mock<ITeamDirectoryService>();
        directory.Setup(x => x.GetTeamPageAsync(It.IsAny<TeamPageRequest>())).ReturnsAsync(new TeamPage([.. teams.Select(TeamSummary.Of)], null));
        directory.Setup(x => x.IsSuspendedAsync(It.IsAny<string>())).ReturnsAsync(false);

        // The state service holds no team: a refused team is never the selection there, whatever the selector shows.
        var state = new Mock<ITeamStateService>();
        state.Setup(x => x.GetSelectedTeamAsync()).ReturnsAsync((ITeam)null);

        Services.AddSingleton(directory.Object);
        Services.AddSingleton(state.Object);
        Services.AddSingleton(_entry.Object);
        Services.AddSingleton(Mock.Of<ITeamOversightService>());
        Services.AddSingleton(Mock.Of<IIconResolver>());
        Services.AddSingleton(texts ?? new DefaultThargaTextProvider());
        Services.AddSingleton<IOptions<ThargaBlazorOptions>>(Options.Create(_options));
        Services.AddRadzenComponents();

        // Radzen's dropdown calls Radzen.preventArrows on first render; strict mode throws on it.
        JSInterop.Mode = JSRuntimeMode.Loose;
        this.AddAuthorization().SetAuthorized("alice");

        var selector = Render<TeamSelector>();
        state.Verify(x => x.SetSelectedTeamAsync(It.IsAny<ITeam>()), Times.Never);

        return selector;
    }

    private sealed class Translating(Dictionary<string, string> texts) : IThargaTextProvider
    {
        public Task<string> GetAsync(TextKey key) => Task.FromResult(texts.GetValueOrDefault(key.Key) ?? key.Default);
    }
}
