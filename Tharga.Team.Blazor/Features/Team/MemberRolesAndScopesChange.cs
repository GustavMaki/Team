namespace Tharga.Team.Blazor.Features.Team;

/// <summary>
/// What <see cref="MemberRolesAndScopesDialog"/> closes with on Save: the tenant roles and the scope overrides chosen, each null when it was not offered or
/// not changed, so only what changed is saved and audited.
/// </summary>
internal sealed record MemberRolesAndScopesChange(string[] Roles, string[] ScopeOverrides)
{
    /// <summary>Whether there is nothing to save.</summary>
    internal bool IsEmpty => Roles == null && ScopeOverrides == null;

    /// <summary>The change from <paramref name="before"/> to <paramref name="after"/> for one of the two editors; null when it was not offered or holds the same values, in any order.</summary>
    internal static string[] Of(bool offered, IReadOnlyCollection<string> before, IReadOnlyCollection<string> after)
    {
        if (!offered) return null;

        var was = before ?? [];
        var now = after ?? [];
        return was.ToHashSet(StringComparer.Ordinal).SetEquals(now) ? null : now.ToArray();
    }
}
