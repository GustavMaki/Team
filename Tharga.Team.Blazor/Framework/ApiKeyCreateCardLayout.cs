using System.Globalization;
using System.Text;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// How <c>ApiKeyView</c>'s create card fits its own width (Tharga/Team#581). It never scrolls sideways: below the width the whole row needs it
/// leaves out the Scopes editor, then the Roles editor, and below that the fields wrap, with Create last. Both editors are on the key's row menu
/// once it exists, so nothing is lost, and a hint says so while one is left out.
/// </summary>
/// <remarks>
/// <para>
/// <b>Fixed widths, so the thresholds can be computed.</b> Every input on the card has a set width, which makes the width each stage needs a
/// sum of the fields shown. The Personal checkbox and the Create button are sized by their own text, so theirs are estimates. An estimate that
/// is off costs little either way, because the row always wraps: a little early and it leaves Scopes out while it would have fitted, a little
/// late and the row wraps for a moment before Scopes goes.
/// </para>
/// <para>
/// <b>A container query on the card, not a media query,</b> so it follows the space the page gives the card rather than the window.
/// </para>
/// <para>
/// <b>The rules are written into the card, not a stylesheet,</b> so they hold without the host loading the library's scoped CSS bundle, and they
/// use no character that prerendering would HTML-encode: a <c>style</c> element does not decode entities.
/// </para>
/// </remarks>
internal static class ApiKeyCreateCardLayout
{
    /// <summary>The card's own class, and the name of the container its rules query.</summary>
    public const string Block = "tharga-api-key-create";

    public const string Row = Block + "__row";
    public const string RolesField = Block + "__field--roles";
    public const string ScopesField = Block + "__field--scopes";
    public const string ScopesHint = Block + "__hint--scopes";
    public const string RolesHint = Block + "__hint--roles";

    /// <summary>For an input, to fill the fixed width of its field.</summary>
    public const string Fill = "width: 100%;";

    /// <summary>The row's gap, in rem.</summary>
    public const decimal Gap = 1m;

    public const decimal NameWidth = 11m;
    public const decimal AccessLevelWidth = 10m;
    public const decimal RolesWidth = 12m;
    public const decimal ScopesWidth = 12m;
    public const decimal ExpiryDateWidth = 10m;

    /// <summary>An estimate: the checkbox is sized by its label.</summary>
    public const decimal PersonalWidth = 7m;

    /// <summary>An estimate: the button is sized by its text.</summary>
    public const decimal CreateWidth = 7.5m;

    /// <summary>What the card needs for the fields it shows.</summary>
    public static ApiKeyCreateCardFit For(bool roles, bool scopes, bool expiryDate, bool personal)
    {
        var widths = new List<decimal> { NameWidth, AccessLevelWidth };
        if (roles) widths.Add(RolesWidth);
        if (scopes) widths.Add(ScopesWidth);
        if (expiryDate) widths.Add(ExpiryDateWidth);
        if (personal) widths.Add(PersonalWidth);
        widths.Add(CreateWidth);

        var whole = widths.Sum() + Gap * (widths.Count - 1);
        var withoutScopes = scopes ? whole - ScopesWidth - Gap : whole;

        var modifier = $"{Block}--{Flag('r', roles)}{Flag('s', scopes)}{Flag('e', expiryDate)}{Flag('p', personal)}";
        return new ApiKeyCreateCardFit(modifier, scopes ? whole : null, roles ? withoutScopes : null, scopes);
    }

    /// <summary>A field's fixed width, as an inline style.</summary>
    public static string Width(decimal rem) => $"width: {Rem(rem)};";

    internal static string Rem(decimal value) => value.ToString(CultureInfo.InvariantCulture) + "rem";

    private static string Flag(char name, bool on) => $"{name}{(on ? 1 : 0)}";
}

/// <summary>The widths at which one create card leaves out its editors, and the rules that do it.</summary>
/// <param name="Modifier">The card's class for this set of fields, so two views with different fields keep their own widths.</param>
/// <param name="LeaveOutScopesBelow">In rem; null when the card has no Scopes editor.</param>
/// <param name="LeaveOutRolesBelow">In rem; null when the card has no Roles editor.</param>
/// <param name="ScopesShown">Whether the card has a Scopes editor, which decides what the Roles hint says.</param>
internal sealed record ApiKeyCreateCardFit(string Modifier, decimal? LeaveOutScopesBelow, decimal? LeaveOutRolesBelow, bool ScopesShown)
{
    // A container query has no "less than" that avoids '<', which prerendering would encode; this stands in for it.
    private const decimal Below = 0.01m;

    public bool LeavesAnythingOut => LeaveOutScopesBelow.HasValue || LeaveOutRolesBelow.HasValue;

    /// <summary>The hint shown once Roles is left out: by then Scopes is too, when the card has it.</summary>
    public TextKey RolesHint => ScopesShown ? ApiKeyViewText.RolesAndScopesLater : ApiKeyViewText.RolesLater;

    /// <summary>The card's stylesheet; empty when nothing can be left out.</summary>
    public string Rules()
    {
        if (!LeavesAnythingOut) return "";

        var block = ApiKeyCreateCardLayout.Block;
        var css = new StringBuilder();
        css.Append($".{block} {{ container-type: inline-size; container-name: {block}; }}\n");
        foreach (var hint in new[] { ApiKeyCreateCardLayout.ScopesHint, ApiKeyCreateCardLayout.RolesHint })
            css.Append($".{hint} {{ display: none; margin-top: 0.5rem; color: var(--rz-text-secondary-color); }}\n");

        // Both stages match below the narrower width, so the Roles stage comes second and its hint wins.
        if (LeaveOutScopesBelow is { } scopes)
        {
            Stage(css, scopes,
                (ApiKeyCreateCardLayout.ScopesField, "none"),
                (ApiKeyCreateCardLayout.ScopesHint, "block"));
        }

        if (LeaveOutRolesBelow is { } roles)
        {
            Stage(css, roles,
                (ApiKeyCreateCardLayout.RolesField, "none"),
                (ApiKeyCreateCardLayout.ScopesHint, "none"),
                (ApiKeyCreateCardLayout.RolesHint, "block"));
        }

        return css.ToString();
    }

    private void Stage(StringBuilder css, decimal below, params (string Element, string Display)[] rules)
    {
        css.Append($"@container {ApiKeyCreateCardLayout.Block} (max-width: {ApiKeyCreateCardLayout.Rem(below - Below)}) {{\n");
        foreach (var (element, display) in rules)
            css.Append($"  .{Modifier} .{element} {{ display: {display}; }}\n");
        css.Append("}\n");
    }
}
