using System.Globalization;
using System.Text.RegularExpressions;
using Tharga.Team.Blazor.Framework;
using L = Tharga.Team.Blazor.Framework.ApiKeyCreateCardLayout;

namespace Tharga.Team.Blazor.Tests;

/// <summary>
/// The widths at which <c>ApiKeyView</c>'s create card leaves out the Scopes editor, then the Roles editor, rather than scrolling sideways
/// (Tharga/Team#581).
/// </summary>
public class ApiKeyCreateCardLayoutTests
{
    private const decimal Always = L.NameWidth + L.AccessLevelWidth + L.CreateWidth;

    [Fact]
    public void WithEveryField_ScopesIsLeftOutBelowTheWidthOfTheWholeRow()
    {
        var fit = L.For(roles: true, scopes: true, expiryDate: true, personal: true);

        var whole = Always + L.RolesWidth + L.ScopesWidth + L.ExpiryDateWidth + L.PersonalWidth + 6 * L.Gap;
        Assert.Equal(whole, fit.LeaveOutScopesBelow);
    }

    [Fact]
    public void RolesIsLeftOutBelowTheRowWithoutScopes()
    {
        var fit = L.For(roles: true, scopes: true, expiryDate: true, personal: true);

        Assert.Equal(fit.LeaveOutScopesBelow - L.ScopesWidth - L.Gap, fit.LeaveOutRolesBelow);
    }

    [Fact]
    public void OnlyTheFieldsShown_CountTowardsTheWidth()
    {
        var fit = L.For(roles: true, scopes: true, expiryDate: false, personal: false);

        Assert.Equal(Always + L.RolesWidth + L.ScopesWidth + 4 * L.Gap, fit.LeaveOutScopesBelow);
    }

    [Fact]
    public void WithoutTheScopesEditor_RolesIsLeftOutBelowTheWholeRow()
    {
        var fit = L.For(roles: true, scopes: false, expiryDate: false, personal: true);

        Assert.Null(fit.LeaveOutScopesBelow);
        Assert.Equal(Always + L.RolesWidth + L.PersonalWidth + 4 * L.Gap, fit.LeaveOutRolesBelow);
    }

    [Fact]
    public void WithoutTheRolesEditor_OnlyScopesIsLeftOut()
    {
        var fit = L.For(roles: false, scopes: true, expiryDate: false, personal: false);

        Assert.Equal(Always + L.ScopesWidth + 3 * L.Gap, fit.LeaveOutScopesBelow);
        Assert.Null(fit.LeaveOutRolesBelow);
    }

    /// <summary>With neither editor there is nothing to leave out: the fields only wrap, and no rules are written.</summary>
    [Fact]
    public void WithNeitherEditor_NothingIsLeftOut()
    {
        var fit = L.For(roles: false, scopes: false, expiryDate: true, personal: true);

        Assert.False(fit.LeavesAnythingOut);
        Assert.Equal("", fit.Rules());
    }

    /// <summary>Both stages match below the narrower width, so the Roles stage has to come second for its hint to win.</summary>
    [Fact]
    public void TheRules_LeaveOutScopesBeforeRoles()
    {
        var rules = L.For(roles: true, scopes: true, expiryDate: false, personal: false).Rules();

        var scopesOut = rules.IndexOf($"{L.ScopesField} {{ display: none; }}", StringComparison.Ordinal);
        var rolesOut = rules.IndexOf($"{L.RolesField} {{ display: none; }}", StringComparison.Ordinal);
        Assert.True(scopesOut >= 0, rules);
        Assert.True(rolesOut > scopesOut, rules);
    }

    [Fact]
    public void TheRules_QueryTheCardItself_NotTheWindow()
    {
        var rules = L.For(roles: true, scopes: true, expiryDate: false, personal: false).Rules();

        Assert.Contains($".{L.Block} {{ container-type: inline-size; container-name: {L.Block}; }}", rules);
        Assert.Contains($"@container {L.Block} (max-width:", rules);
        Assert.DoesNotContain("@media", rules);
    }

    /// <summary>A decimal comma would make every width and threshold invalid CSS, which a browser drops without a word.</summary>
    [Fact]
    public void TheRules_AreTheSameInEveryCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");

            var fit = L.For(roles: true, scopes: true, expiryDate: true, personal: true);

            Assert.DoesNotContain(",", fit.Rules());
            Assert.DoesNotContain(",", L.Width(L.PersonalWidth + 0.25m));
            Assert.Equal("width: 7.25rem;", L.Width(7.25m));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// Prerendering HTML-encodes text, and a <c>style</c> element does not decode entities, so a quote or a <c>&lt;</c> would arrive in the stylesheet
    /// as <c>&amp;quot;</c> or <c>&amp;lt;</c> and break the rule it is in.
    /// </summary>
    [Fact]
    public void TheRules_HoldNothingThatPrerenderingWouldEncode()
    {
        var rules = L.For(roles: true, scopes: true, expiryDate: true, personal: true).Rules();

        Assert.Matches(new Regex(@"^[A-Za-z0-9 ._\-{}:;()@\n]+$"), rules);
    }

    /// <summary>Two views on one page with different fields must not pick up each other's widths.</summary>
    [Fact]
    public void EachSetOfFields_HasItsOwnModifier()
    {
        bool[] both = [false, true];
        var modifiers = (from r in both from s in both from e in both from p in both select L.For(r, s, e, p).Modifier).ToArray();

        Assert.Equal(modifiers.Length, modifiers.Distinct().Count());
        Assert.All(modifiers, m => Assert.StartsWith($"{L.Block}--", m));
    }

    [Fact]
    public void TheRules_OnlyTouchTheirOwnModifier()
    {
        var fit = L.For(roles: true, scopes: true, expiryDate: false, personal: true);

        var staged = fit.Rules().Split('\n').Where(x => x.StartsWith("  .")).ToArray();
        Assert.NotEmpty(staged);
        Assert.All(staged, x => Assert.StartsWith($"  .{fit.Modifier} ", x));
    }

    [Theory]
    [InlineData(true, "team.apiKeys.rolesAndScopesLater")]
    [InlineData(false, "team.apiKeys.rolesLater")]
    public void TheRolesHint_NamesScopesToo_WhenScopesWasLeftOutFirst(bool scopes, string expected)
    {
        var fit = L.For(roles: true, scopes: scopes, expiryDate: false, personal: false);

        Assert.Equal(expected, fit.RolesHint.Key);
    }

    [Theory]
    [InlineData("team.apiKeys.scopesLater")]
    [InlineData("team.apiKeys.rolesLater")]
    [InlineData("team.apiKeys.rolesAndScopesLater")]
    public void EachHint_PointsAtTheRowMenu_AndIsInTheCatalogue(string key)
    {
        var text = Assert.Single(ApiKeyViewText.All, x => x.Key == key);

        Assert.Contains("{0}", text.Default);
    }
}
