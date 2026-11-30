# Plan: sensitive mail (#559), auditing "end my other sessions" (#569)

## Steps

- [x] 1. NuGet update check. `dotnet outdated` lists only packages under recorded holds (.NET 11 packages on the
  net10.0 target, MailKit 5 #469, Swashbuckle 11 on net10.0, Serilog.AspNetCore 11 in the sample, Roslyn 4.8 in the
  analyzer). Nothing to apply, so no `chore(deps)` commit.
- [x] 2. Confirm the plan and the open decisions with the user. Decided 2026-12-01: purge on completion, no
  encryption while queued, invitation mail sensitive, one audit entry per ended session.
- [x] 3. #569 store: new `IUserSessionStore` operation returning the sessions this call ended (default throws
  `NotSupportedException`); Mongo implementation; Blazor test double; store tests (only this call's ends, concurrent
  calls end each once, the caller's own session untouched).
  Done: `EndOthersReturningAsync` (one conditional end per session, as `EnterTeamExclusiveAsync`); 4 store tests.
- [x] 4. #569 service: one `session-ended` entry per ended session (`AuthAuditEntries`), fallback to one entry with the
  count; tests (entries, none at zero, fallback, audit failure does not fail the call, announcement unchanged).
  Done: `AuthAuditEntries.OtherSessionEnded` (per session, team of the ended session, `user.key`) and
  `OtherSessionsEnded` (count under `session.count`); fallback on `NotSupportedException`; 5 new service tests.
- [x] 5. #559 contracts: `UserMail.SensitiveBody`; flag on `UserMailDelivery` and `UserMailHistoryItem`; outbox capability.
  Done: `IUserMailOutbox.PurgesSensitiveBody` (default false).
- [x] 6. #559 Mongo outbox: sensitive text in its own sub-document, unset by every completing write; capability true;
  tests (sent, skipped, failed, postponed keeps it, sent-now, stored-done, non-sensitive unchanged, the log projection).
  Done: `SensitiveContent` sub-document, unset by `CompleteAsync` and `SetOutcomeAsync`; `ToItem(withSensitiveContent)` true only
  for a claim; pages exclude it; `UserMailSensitiveStoreTests` (12).
- [x] 7. #559 queue and dispatcher: carry the flag; refuse on an outbox without the capability; in-memory test outbox
  mirrors the Mongo one; tests.
  Done: the dispatcher needed no change (it sends the claimed item). Refusal is `NotSupportedException`, thrown, not
  recorded (the cause is the host's outbox). `UserMailSensitiveTests` (11).
- [x] 8. #559 reads and views: `GetMailContentAsync` returns no sensitive body; mail log, user history and support
  "in reply to" say the text was not kept; texts registered; tests.
  Done: a **Sensitive** badge in the log and history; the support panel says the text is not kept and has no button.
- [x] 9. #559 the library's invitation mail marked sensitive; test.
  Done: sensitive only when the outbox can purge, so a host's own outbox still sends invitations.
- [x] 10. Version 4.15 in `build.yml`, with a comment naming the new members.
- [x] 11. Full suite, both targets. 17,966 passed, 0 failed (2026-12-01).
- [x] 12. Docs: `user-mail.md` (a *Sensitive mail* section), the sessions part of the implementation guide, READMEs.
- [~] 13. Close-out: NuGet re-check, archive `feature.md` to the Plan directory `done/`, remove `plan/`, final commit
  `feat: sensitive mail and session-end audit complete`.

## Decisions

- One PR for both issues (user).
- The purge rides on the completing write (own sub-document, unset unconditionally), not a second write or a sweep.
- An outbox that cannot purge refuses a sensitive mail rather than keeping it silently.
- File names and sizes are kept (metadata); their bytes already go when any mail is done.
- Batches are not covered; documented.
- No encryption while queued (user, 2026-12-01): seconds of exposure, and the key ring sits unencrypted in the same
  database via `PersistKeysToThargaMongo`.
- The invitation mail is sensitive (user): its link is valid until used.
- #569: one entry per ended session (user), with a count fallback for a store without the new operation.
- #594 (users list sign-in column) comes after this PR (user).

## Last session

2026-11-30: branch created, code read, plan written.
2026-12-01: decisions made (see above); steps 3 to 12 done. Next: close-out, then the PR (push needs the user's yes).
