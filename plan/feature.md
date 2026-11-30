# Feature: sensitive mail, and auditing "end my other sessions"

**Branch:** `feature/sensitive-mail-and-session-end-audit` (off `master`)
**Started:** 2026-11-30
**Release:** minor, **4.15** (new public members). One PR for both (user).
**Closes:** [#559](https://github.com/Tharga/Team/issues/559), [#569](https://github.com/Tharga/Team/issues/569).

**Tier 1** by `mission.md` (security), both filed:

- #559: a mail can carry a credential in its body (a one-time link that opens documents). The outbox keeps the
  whole mail for `UserMailRetention` (90 days) after it is sent, so the credential outlives its use and anyone who
  can read the outbox, or staff reading the mail's content, can read it.
- #569: `IUserSessionService.EndOtherSessionsAsync` ends a person's other sessions without an audit entry, while every
  other end is audited. "Signed out everywhere else" leaves no trace of who did it or which sessions ended.

## Goal

1. A caller can mark one mail as sensitive. Its body and files are kept only while it waits to be sent and are gone
   the moment it is done (sent, skipped or given up), in the same write that records the outcome. Nothing in the log,
   the history or the content read shows them, and those say the content was not kept.
2. Ending one's other sessions writes one audit entry per session it ended, as every other end does.

## Scope

### #559 sensitive mail

- `UserMail.SensitiveBody` (bool, default false).
- **What is kept:** recipient, category, subject, kind, team, status, reason, times, message id, the files' names and
  sizes. **What goes:** the text and HTML bodies and the files' bytes. The subject stays, so the secret must not be in it.
- **The purge is part of completing.** The Mongo outbox keeps a sensitive mail's text in its own sub-document, and
  every write that makes a mail done unsets that sub-document unconditionally, as it already unsets the files' bytes.
  One write, atomic, no extra round trip, nothing to sweep. A mail stored already done (`AddCompletedAsync`) stores no
  sensitive text at all.
- **Not encrypted while queued** (decided 2026-12-01, user): a mail waits seconds, and `PersistKeysToThargaMongo`
  keeps the Data Protection key ring in the same database, unencrypted, so anyone who can read the outbox can read the
  keys too. It would add a way to fail (a key ring not shared between instances) and protect nothing.
- **Never shown:** `GetMailContentAsync` returns no body for a sensitive mail, queued or done. `UserMailDelivery` and
  `UserMailHistoryItem` carry the flag, and the mail log, the user's history and the support "in reply to" panel say
  the text was not kept.
- **An outbox that cannot purge refuses:** a capability on `IUserMailOutbox` (default false, the Mongo outbox true).
  The queue refuses a sensitive mail when the outbox does not declare it, rather than keep the secret silently.
- **Resending:** a failed sensitive mail is queued again with a fresh body; documented.
- The library's own invitation mail carries the invite link, valid until used: marked sensitive (user).
- Not covered: one mail to many (`UserMailBatch`) has no flag; documented.

### #569 session-end audit

- `IUserSessionStore` gains an operation that ends the user's other live sessions and returns the ones this call
  ended (each end conditional, as `EnterTeamExclusiveAsync` does). Default implementation throws
  `NotSupportedException`, so a host's own store keeps working.
- `UserSessionService.EndOtherSessionsAsync` audits one `session-ended` entry per session it ended, reason `Ended`:
  the caller is the person who asked, the team is the one the ended session was in, the user key in the metadata.
  Never the session id. A store without the new operation falls back to today's count and one entry with the count.
- The return value (how many) and the announcement are unchanged. An audit that fails never fails the operation.

## Acceptance criteria

- A sensitive mail that is sent, skipped or given up has no body and no file bytes in the store afterwards; one that
  waits to be retried still has them. A mail that is not sensitive is unchanged.
- No read (`GetMailContentAsync`, the log, the history, `IUserMailQueue.GetAsync`) returns a sensitive body, and each
  says the mail was sensitive.
- An outbox that does not declare the capability makes queuing a sensitive mail throw with a message naming why.
- Ending other sessions writes one entry per ended session, none when none ended, and one with the count from a store
  without the new operation. Two concurrent calls audit each session once.
- Full suite green on net10.0 and net11.0.

## Done when

The PR is open with docs updated (`user-mail.md`, the sessions section of the implementation guide, READMEs where
they mention either), version 4.15, `plan/` removed in the close-out commit.
