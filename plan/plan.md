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
- **Minor release, 4.10.** Adding a public property is additive API. `MAJOR_MINOR` goes to `4.10` in the
  workflow.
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
- [~] 4. Docs: implementation guide session limits, README, `MAJOR_MINOR` 4.10.
- [ ] 5. Full test suite, push the branch for testing.

## Last session

2026-11-28: branch created, issue assigned, plan written. Next: confirm the decisions above, then step 0.

## README changes needed at completion

Probably none: the root README says "the newest sign-in wins", still true as a person reads it. Check it.
