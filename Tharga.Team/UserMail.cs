namespace Tharga.Team;

/// <summary>A mail to one user, in one category, as it is handed to <see cref="IUserMailQueue"/>.</summary>
/// <remarks>
/// <b>A user is named by key, not by address:</b> the address is read from the user record when the mail is sent, as
/// is whether the user still receives the category, so a change made after queuing is honoured. Only a mail in a
/// required category may name an address alone, for someone who has no user record yet, such as a person invited to
/// a team.
/// </remarks>
public sealed record UserMail
{
    /// <summary>The key of the user the mail is for; null only for a mail to <see cref="RecipientAddress"/> alone.</summary>
    public string RecipientUserKey { get; init; }

    /// <summary>The address a mail with no user key goes to, accepted only in a required category; ignored when a user key is given.</summary>
    public string RecipientAddress { get; init; }

    /// <summary>The name a mail with no user key is addressed to, or null.</summary>
    public string RecipientName { get; init; }

    /// <summary>The key of a registered category; an unknown key is refused when the mail is queued.</summary>
    public required string Category { get; init; }

    /// <summary>The subject line.</summary>
    public required string Subject { get; init; }

    /// <summary>The body as HTML; sanitized when queued, and the text body is derived from it when none is given.</summary>
    public string BodyHtml { get; init; }

    /// <summary>The body as plain text; required when there is no HTML body.</summary>
    public string Body { get; init; }

    /// <summary>Files sent with the mail, held in the queue until it is sent and within the configured limits.</summary>
    public UserMailAttachment[] Attachments { get; init; } = [];

    /// <summary>Where replies go instead of the configured reply address; null uses the configured one.</summary>
    public string ReplyTo { get; init; }

    /// <summary>A key that makes queuing idempotent: a second mail with the same key is not queued again.</summary>
    public string DeduplicationKey { get; init; }

    /// <summary>Which kind of mail it is, shown in the recipient's history; default <see cref="UserMailKind.Mail"/>.</summary>
    public UserMailKind Kind { get; init; } = UserMailKind.Mail;

    /// <summary>The key of the team the mail is about, such as the one an invitation is to, so the mail log can be filtered by organisation; null when it belongs to none or to several.</summary>
    public string TeamKey { get; init; }

    /// <summary>The key of the user who sent it, such as the staff member who wrote a message; null for mail the application sends on its own. Shown in the mail log.</summary>
    public string SentByUserKey { get; init; }

    /// <summary>The address the mail is sent from, when the caller knows it, as a support answer does; null for the configured sender, which is recorded when the mail is sent.</summary>
    public string FromAddress { get; init; }

    /// <summary>The support case the mail is about, so the log can point back to it; null for mail that is not part of a case.</summary>
    public string CaseId { get; init; }

    /// <summary>
    /// The name this one mail is sent under, such as the person answering, shown as <c>Anna Lind &lt;configured address&gt;</c>. Only the name changes: the address stays
    /// the configured one, so SPF and DKIM are unaffected. Null sends it under the configured sender's name, as before. Kept with the mail, so the log records it.
    /// </summary>
    /// <remarks>Cleaned when queued: line breaks, other control characters and angle brackets are taken out; a name longer than 100 characters is refused.</remarks>
    public string FromName { get; init; }

    /// <summary>
    /// The <c>Message-ID</c> of the mail this one answers, written as the <c>In-Reply-To</c> header so the recipient's mail client threads it with that mail. Null writes none.
    /// A value that is not one message id, with a line break, a space or an unbalanced angle bracket, is refused when the mail is queued.
    /// </summary>
    public string InReplyTo { get; init; }

    /// <summary>
    /// The <c>Message-ID</c>s of the conversation so far, oldest first, written as the <c>References</c> header; <see cref="InReplyTo"/> is added at the end when it is not in the
    /// list. Null or empty writes none beyond that. A value that is not a message id is refused when the mail is queued. A host stores each <see cref="UserMailDelivery.MessageId"/> it
    /// is given, and passes them here on the next mail of the conversation.
    /// </summary>
    public string[] References { get; init; }

    /// <summary>
    /// Whether the body carries something that must not outlive the sending, such as a one-time link (Tharga/Team#559). The text, the HTML and the files' bytes are
    /// kept only while the mail waits to be sent, and are removed in the same write that records it sent, skipped or given up. The log and the recipient's history keep
    /// what it was (recipient, category, subject, status, times, the files' names and sizes) and say that its text was not kept. Default false.
    /// </summary>
    /// <remarks>
    /// The subject is kept, so the secret must not be in it. Nothing reads the text back while the mail waits either: only the sender that claims it does. A sensitive
    /// mail is refused when the outbox cannot remove its text (<see cref="IUserMailOutbox.PurgesSensitiveBody"/>); the MongoDB outbox can. A sensitive mail that was
    /// given up cannot be sent again from the log, since its text is gone: queue it again with a fresh body. One mail to many (<see cref="UserMailBatch"/>) has no such flag.
    /// </remarks>
    public bool SensitiveBody { get; init; }
}

/// <summary>A file sent with a <see cref="UserMail"/>.</summary>
public sealed record UserMailAttachment
{
    /// <summary>The name the recipient sees; it is sanitized when the mail is sent.</summary>
    public required string FileName { get; init; }

    /// <summary>The declared content type; one that does not parse is sent as <c>application/octet-stream</c>.</summary>
    public required string ContentType { get; init; }

    /// <summary>The file's bytes; null once the mail has been sent or given up, when only the description is kept.</summary>
    public byte[] Content { get; init; }

    /// <summary>The size in bytes, kept when the content is no longer.</summary>
    public long Size { get; init; }

    /// <summary>The Content-ID the HTML body names the file by as <c>cid:</c>, without angle brackets; null for a plain attachment.</summary>
    public string ContentId { get; init; }
}
