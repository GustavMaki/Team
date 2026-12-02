namespace Tharga.Team.Blazor.Framework;

/// <summary>Localizable strings rendered when the host's team entry guard refuses a team: <c>TeamEntryNotice</c> and the team selector.</summary>
public static class TeamEntryText
{
    /// <summary>Heading of the notice.</summary>
    public static readonly TextKey Title = new("team.entry.title", "You cannot work in this team yet");

    /// <summary>Shown when the guard gave no reason of its own.</summary>
    public static readonly TextKey DefaultReason = new("team.entry.reason", "Entry to this team is not allowed right now.");

    /// <summary>The button that sends the caller to do what the guard asks, such as signing in more strongly.</summary>
    public static readonly TextKey Continue = new("team.entry.continue", "Continue");

    /// <summary>The badge beside the selector when the chosen team was refused.</summary>
    public static readonly TextKey Badge = new("team.entry.badge", "Not allowed");

    /// <summary>Every key here, for the component building its <see cref="TextSet"/>.</summary>
    public static readonly TextKey[] All = [Title, DefaultReason, Continue, Badge];

    /// <summary>
    /// The badge and the reason for <paramref name="decision"/> in the viewer's words: the decision's own keys looked up through
    /// <paramref name="provider"/> where it gave them (Tharga/Team#602), else its fixed words, else the library's (from <paramref name="text"/>).
    /// </summary>
    /// <remarks>
    /// Resolved here, in the circuit that shows them, rather than by the guard: the guard also runs while the claims are built for a plain HTTP request,
    /// outside the viewer's language. Never throws, as <see cref="ThargaTextProviderExtensions.ResolveAsync"/> does not.
    /// </remarks>
    internal static async Task<TeamEntryWords> ResolveAsync(IThargaTextProvider provider, TextSet text, TeamEntryDecision decision)
    {
        var badge = new TextKey(decision?.BadgeKey, decision?.Badge ?? text[Badge]);
        var reason = new TextKey(decision?.ReasonKey, decision?.Reason ?? text[DefaultReason]);

        TextKey[] keys = [.. new[] { badge, reason }.Where(x => !string.IsNullOrEmpty(x.Key))];
        var resolved = keys.Length == 0 ? TextSet.Empty : await provider.ResolveAsync(keys);

        return new TeamEntryWords(Of(badge), Of(reason));

        string Of(TextKey key) => string.IsNullOrEmpty(key.Key) ? key.Default : resolved[key];
    }
}

/// <summary>What the badge and the notice say about a refused team, in the viewer's words.</summary>
internal sealed record TeamEntryWords(string Badge, string Reason);
