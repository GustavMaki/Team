# Plan: single-session mode decides "newest" by when the session started (#571)

## Decisions (confirmed 2026-11-28)

- **A new `UserSession.StartedAt`, not a new meaning for `SignedInAt`.** The issue asks for both questions to
  be answered: "which session is newest" by when it started, "how long since the person proved who they are"
  by `auth_time`. One field cannot carry both. `SignedInAt` keeps its meaning, so a max age is unchanged.
- **Not `required`.** `UserSession` is public and a host may build it in its own store; a required member
  would break their compile. A store that does not set it leaves the default, and keeps comparing whatever it
  compared before.
- **Set to the service's clock for every origin, adopted cookies included.** An adopted session is then as new
  as its adoption. Adoption happens once per cookie, at the upgrade, so this decides only which of two
  pre-upgrade devices wins on the first day; ranking it by the cookie's issue time instead would add a second
  rule for a one-off case.
- **Old documents fall back to `SignedInAt`.** The MongoDB entity's `StartedAt` is nullable, and a missing value
  reads as `SignedInAt`. That is never later than when the session really started, so a new session beats an
  old one that started earlier, and old sessions compare among themselves exactly as before. No migration.
- **Minor release.** Adding a public property is additive API. Planned as 4.10, but 4.10.0 went out from
  #579's merge first. Rebased onto master (2026-11-29), which already has `MAJOR_MINOR` 4.11 for #580, #583
  and #584 and whose 4.11.0 release run is still waiting, so this ships in 4.11.0 with them. The branch's own
  `build: version 4.10` and `chore(deps)` commits were dropped by the rebase, as master already had both.
- **Packages:** HtmlSanitizer 11.0.26 → 11.0.74 (on net8.0+ it now needs AngleSharp 1.11.0, which we already
  have, and AngleSharp.Css 1.6.0) and `MsExtensionsAiVersion` 10.11.0 → 10.11.1 on net10.0. Everything else
  `dotnet outdated` lists stays under a recorded hold: 11.x Microsoft/System packages on net10.0 (per-framework
  rule), Swashbuckle on net10.0 (csproj note), MailKit 5 (#469), Serilog.AspNetCore 11 in the sample (samples
  stay on .NET 10).

## Steps

- [x] 0. NuGet update as above, build and full test suite, own `chore(deps): nuget update` commit.
      17,404 tests: 17,403 passed; `AnAddressThatCannotBeReached_IsSaidSo` (Anthropic, known to fail under parallel
      load) failed once and passed on rerun.
- [x] 1. Domain and service: `UserSession.StartedAt`; `StartSessionAsync` sets it to now. Tests: set for each
      origin, `SignedInAt` still `auth_time`, max age still counts from `SignedInAt`.
      Done; `SignedInAt` remarks say it is not when the session began. 4 new service tests, JSON round trip extended.
- [x] 2. MongoDB: entity field (nullable), mapping with the fallback, `EnterTeamExclusiveAsync` compares it.
      Tests: newest by start against older `auth_time`, a stored document with no `StartedAt`, tie, round trip.
      Done. A session handed over with no start time is stored with none, so it too reads as its sign-in. The
      exclusive-entry tests now set start times; 7 new tests, including the issue's laptop/phone case.
- [x] 3. Contract and doubles: `IUserSessionStore` docs, the in-memory store. The issue's phone/laptop case
      through the session evaluator.
      Done. The contract says newer is by `StartedAt`, a session with none counts from its sign-in, a tie goes to
      the session entering. End-to-end test starts both sessions through the service with real `auth_time` claims.
- [x] 4. Docs: implementation guide session limits, README, `MAJOR_MINOR` 4.10.
      Done: the session-limits bullet says newer means started later and a max age still counts from `auth_time`;
      the README line too; `build: version 4.10` as its own commit.
- [x] 5. Full test suite, push the branch for testing. Push approved 2026-11-29 ("lets push #571 and create a pr").
      After the rebase onto master: 17,634 tests, two failures, both the Anthropic factory's known timeouts under
      load (one per framework); the project alone passes 34 of 34. Close-out `dotnet outdated`: holds only.
      17,428 tests on net10.0 and net11.0, 24 new: all pass but
      `SupportAssistantLimitViewTests.ATeamLimitOfNone_IsKeptAsNone_WhenEdited` on net11.0, which fails now and then
      under parallel load (known since #574), passes alone 5 of 5 and passed in the step 0 run. No new warnings.
      Push waits for approval.

## Last session

2026-11-28: plan confirmed, steps 0-4 done, full suite green apart from the known flaky view test. Next: push for
testing on approval, then the close-out commit and the PR. A separate issue drafted, not posted: a max age counts
from `auth_time`, so a silent single sign-on older than the max age signs the person straight back out.

## README changes needed at completion

Done in step 4: the root README's session-limits line says the session started last wins.
