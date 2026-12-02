using Tharga.Team.Blazor.Features.Authentication;
using Tharga.Team.Blazor.Framework;

namespace Tharga.Team.Blazor.Features.Team;

/// <summary>
/// Which moves to another page send a caller whose selection waits for a step-up to do it (Tharga/Team#602): a change of path, except to the pages the
/// library itself sends people to without a team.
/// </summary>
/// <remarks>
/// <b>The library's own pages do not count.</b> The team page is where a caller with several teams goes to switch or leave one, the profile and the page for
/// creating a team need no team, signing out must never become a step-up, and going to the step-up page itself is already doing it. A host mounting one
/// of them elsewhere moves the exemption with it, because the paths are read from the same options the menu uses.
/// </remarks>
internal static class TeamEntryNavigation
{
    /// <summary>The library's pages that need no team, as base-relative paths, for <paramref name="options"/> and, when it is in use, the library's sign-in.</summary>
    public static string[] ExemptPaths(ThargaBlazorOptions options, ThargaAuthOptions auth)
        => [.. new[]
            {
                TeamMenuNavigation.Resolve(options?.TeamPath, TeamMenuNavigation.DefaultTeamPath),
                TeamMenuNavigation.Resolve(options?.ProfilePath, TeamMenuNavigation.DefaultProfilePath),
                options?.CreateTeamPath,
                auth?.LogoutPath
            }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(PathOf)];

    /// <summary>
    /// The path of a base-relative address, without its query, fragment or surrounding slashes, so that two addresses of one page compare equal. Null for
    /// null.
    /// </summary>
    public static string PathOf(string relative)
    {
        if (relative == null) return null;

        var end = relative.IndexOfAny(['?', '#']);
        return (end < 0 ? relative : relative[..end]).Trim('/');
    }

    /// <summary>Whether <paramref name="path"/> is one of <paramref name="exempt"/>, or a page below one of them.</summary>
    public static bool IsExempt(string path, IEnumerable<string> exempt)
        => path != null && exempt.Any(x => x != null
                                           && (string.Equals(path, x, StringComparison.OrdinalIgnoreCase)
                                               || (x.Length > 0 && path.StartsWith(x + "/", StringComparison.OrdinalIgnoreCase))));
}
