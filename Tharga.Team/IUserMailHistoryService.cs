namespace Tharga.Team;

/// <summary>The mail sent to one user — messages, notices, mail queued on its own and invitations — read by that user or by staff holding <see cref="SystemUserScopes.Manage"/>.</summary>
/// <remarks>
/// <b>Checked in the service, not by scope attributes</b>, because the rule is "your own, or anyone's with
/// <c>users:manage</c>", which a scope alone cannot say. A caller who is neither is refused with
/// <see cref="UnauthorizedAccessException"/>, and the refusal is audited; staff reading someone else's history is
/// audited too, with how many mails were read and never an address.
/// <para>
/// A user's history holds every mail queued for their key, and every mail queued to their current address alone,
/// such as the invitation that brought them in. It reaches back as far as the queue keeps mail.
/// </para>
/// </remarks>
public interface IUserMailHistoryService
{
    /// <summary>One page of the mail sent to the signed-in user, newest first; empty when nobody is signed in.</summary>
    /// <exception cref="ArgumentException">The cursor was not issued for this list.</exception>
    Task<UserMailHistoryPage> GetMineAsync(string cursor = null, int pageSize = 20, CancellationToken cancellationToken = default);

    /// <summary>One page of the mail sent to the user with this key, newest first.</summary>
    /// <exception cref="ArgumentException">The user key is empty, or the cursor was not issued for this list.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not this user and does not hold <c>users:manage</c>.</exception>
    Task<UserMailHistoryPage> GetForUserAsync(string userKey, string cursor = null, int pageSize = 20, CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of all mail the application sent or tried to send — to users and, for staff messages to contacts, to addresses
    /// alone — newest first and narrowed by <paramref name="filter"/>, for staff holding <see cref="SystemUserScopes.Manage"/>.
    /// </summary>
    /// <remarks>
    /// Read by staff only, never by the user the mail is for: it is audited with how many mails were read and never an
    /// address, and a refusal is audited too. Bodies and files are not returned. Each item names the user it is for when it
    /// is for one, and the team when the mail records one.
    /// </remarks>
    /// <exception cref="ArgumentException">The cursor was not issued for this list.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller does not hold <c>users:manage</c>.</exception>
    Task<UserMailHistoryPage> ListAllAsync(UserMailFilter filter = null, string cursor = null, int pageSize = 50, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"'{GetType().Name}' does not implement {nameof(ListAllAsync)}.");

    /// <summary>One mail by its id, as the log lists it — subject, status, reason, From, Reply-To and who sent it — without its body or files; null when there is no such mail.</summary>
    /// <remarks>
    /// For a host that shows the sender what became of their mail without granting the whole log: the caller must be the user who sent it, or hold <see cref="SystemUserScopes.Manage"/>. Anybody else is refused, whether or not the id exists, so the refusal tells nothing about it. Staff reading a mail they did not send is audited.
    /// </remarks>
    /// <exception cref="UnauthorizedAccessException">The caller did not send the mail and does not hold <c>users:manage</c>.</exception>
    Task<UserMailHistoryItem> GetMailAsync(string id, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"'{GetType().Name}' does not implement {nameof(GetMailAsync)}.");

    /// <summary>
    /// One mail by its id with its text, as it was sent; null when there is no such mail, for instance because it has expired from the log. A sensitive mail
    /// (<see cref="UserMail.SensitiveBody"/>) is returned without its text, queued or done.
    /// </summary>
    /// <remarks>
    /// Read by staff holding <see cref="SystemUserScopes.Manage"/> only, the same as the whole mail log, and never by the user the mail is for or the one who sent it: this
    /// shows what was written, which the other reads do not. Every read is audited with the mail's id and never an address, and a refusal is audited too. Used to show
    /// a support case the mail it answers (Tharga/Team#529).
    /// </remarks>
    /// <exception cref="UnauthorizedAccessException">The caller does not hold <c>users:manage</c>.</exception>
    Task<UserMailContent> GetMailContentAsync(string id, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"'{GetType().Name}' does not implement {nameof(GetMailContentAsync)}.");
}

/// <summary>A mail in the log together with what it said.</summary>
public sealed record UserMailContent
{
    /// <summary>The mail as the log lists it: subject, status, addressee, when it was sent and who sent it.</summary>
    public required UserMailHistoryItem Mail { get; init; }

    /// <summary>The text of the mail, after sanitizing; null when it was sent as HTML alone, or was sensitive (<see cref="UserMailHistoryItem.SensitiveBody"/>).</summary>
    public string Body { get; init; }

    /// <summary>The HTML of the mail, after sanitizing; null when it was sent as text alone, or was sensitive.</summary>
    public string BodyHtml { get; init; }
}

/// <summary>One mail in a user's history.</summary>
public sealed record UserMailHistoryItem
{
    /// <summary>The mail's id.</summary>
    public required string Id { get; init; }

    /// <summary>Which kind of mail it was.</summary>
    public required UserMailKind Kind { get; init; }

    /// <summary>The key of the category it was sent in.</summary>
    public required string Category { get; init; }

    /// <summary>The subject line.</summary>
    public required string Subject { get; init; }

    /// <summary>Where it stands.</summary>
    public required UserMailStatus Status { get; init; }

    /// <summary>Why it was skipped or failed, or why the last attempt did not succeed while it waits to be tried again.</summary>
    public string Reason { get; init; }

    /// <summary>The address it was addressed to; null until it is sent, unless it was queued to an address alone.</summary>
    public string Address { get; init; }

    /// <summary>When it was queued, in UTC.</summary>
    public required DateTime QueuedAt { get; init; }

    /// <summary>When it last changed, in UTC.</summary>
    public required DateTime ChangedAt { get; init; }

    /// <summary>The key of the user it is for; null for a mail to an address alone. Set in the global log only.</summary>
    public string RecipientUserKey { get; init; }

    /// <summary>The name of the user it is for, or of the contact or invited person it is addressed to when it has one. Set in the global log only.</summary>
    public string RecipientName { get; init; }

    /// <summary>The key of the team it is about; null when it records none. Set in the global log only.</summary>
    public string TeamKey { get; init; }

    /// <summary>The key of the user who sent it; null when the application did.</summary>
    public string SentByUserKey { get; init; }

    /// <summary>The name of the user who sent it, when it is known. Set in the global log and in a single mail read by its id.</summary>
    public string SentByName { get; init; }

    /// <summary>The address it was sent from; null until it is sent.</summary>
    public string FromAddress { get; init; }

    /// <summary>The address replies were asked to go to; null when there was none, or until it is sent.</summary>
    public string ReplyTo { get; init; }

    /// <summary>The support case it is part of, or null.</summary>
    public string CaseId { get; init; }

    /// <summary>Whether it was sent as sensitive (<see cref="UserMail.SensitiveBody"/>): its text is not kept once it is done, and never shown.</summary>
    public bool SensitiveBody { get; init; }
}

/// <summary>One page of a user's mail history, newest first.</summary>
public sealed record UserMailHistoryPage
{
    /// <summary>The mails on this page, newest first.</summary>
    public UserMailHistoryItem[] Items { get; init; } = [];

    /// <summary>The cursor of the next page, or null when this is the last.</summary>
    public string NextCursor { get; init; }
}
