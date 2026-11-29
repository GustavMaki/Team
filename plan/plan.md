# Plan: duplicate Identity rows no longer break sign-in (Tharga/Team#587)

Branch: `fix/duplicate-user-identity` (from master `b26e688e`).

## Decisions (to confirm)

- **Every Team collection with a unique index, not only the user collection.** Each relies on that index for
  correctness under concurrent writes, and on a fresh database each has the same gap. One rule with one test
  keeps a future collection from missing it. The cost is that a collection is created, empty, the first time it is
  read, even if nothing writes to it. The override also wins over a creation strategy configured for the
  database, which is what these collections need.
- **The oldest row wins.** It is deterministic, and the oldest row is the one created first. Team's user
  repository does not read teams, so it cannot prefer the row a membership refers to. The race leaves at most one
  page's worth of writes against the other rows, and the logged error names the identity so an operator can tidy
  up.
- **One error per identity per process**, not one per page.
- **Version:** no public API added (an override of an existing virtual member, internal types otherwise). It
  stays on 4.11, so it ships in 4.11.0 if merged before that release is approved, otherwise as a patch. No
  `build:` commit.
- **Packages:** `dotnet outdated` at the start lists only packages under a recorded hold; no `chore(deps)` commit.

## Steps

- [x] 0. NuGet update: holds only, nothing to apply.
- [x] 1. Confirm this plan. Confirmed ("go"), decisions as written.
- [x] 2. `CreateOnGet` on the 23 collections with a unique index. Test: every `DiskRepositoryCollectionBase`
      subclass in `Tharga.Team.MongoDB` and `Tharga.Team.Service` that declares a unique index reports
      `CreateOnGet`.
      Done: 24 classes in 23 files (`UserNoticePreferenceCollection.cs` holds two). `UniqueIndexCreateStrategyTests`
      in both test projects, since `Tharga.Team.MongoDB.Tests` does not reference the service assembly; the MongoDB one
      also checks a host's subclass of the user collection. Removing the override from the user and API key collections
      fails both, as it should.
- [x] 3. `UserRepository.GetAsync(identity)`: none, one, several (oldest, one error per identity). Tests on the
      repository, and `GetUserAsync` with duplicates returning the oldest instead of throwing. The race tests stay
      green.
      Done: reads every row with the identity; several give the lowest `_id`. The error names the collection (from
      the concrete collection, else "user"), the count, the identity and the key kept, once per process per identity.
      The repository takes an optional logger. `UserRepositoryDuplicateIdentityTests`, 7 tests; MongoDB tests 661/661.
- [x] 4. Startup check for the user collection: touches it, logs a failed `Identity` index, guards everything.
      Registered only with the user repository. Tests in the style of `SupportCollectionWarmUpTests`.
      Done: `UserCollectionCheck<TUserEntity>`, a singleton hosted service with its own scope and a background task. It
      opens the collection with a read that matches nothing (`FirstOrDefault`, so duplicates cannot make it throw),
      then logs each failed index as an error, the `Identity` one saying to remove the extra rows. Anything thrown is
      logged at debug. `UserCollectionCheckTests`, 9 tests; MongoDB tests 670/670.
- [x] 5. Docs (`docs:` commit): implementation guide, the user repository section (collection created on first
      access, duplicates and the error to look for); README if it covers the user collection.
      Done: a "One user per identity" section in the guide, before "Members with no access level"; a paragraph under
      the MongoDB README's "Adding per-deployment User indices", where a subclass is shown. The root README does not
      cover the user collection.
- [x] 6. Full test suite on net10.0 and net11.0.
      17,680 tests, two failures: the Anthropic factory's known timeouts under load; that project alone passes 34 of
      34. No new warnings (the six CS1574 are the existing ones in the Blazor support views).

## Last session

2026-11-29: plan confirmed, steps 2-6 done and committed, not pushed. Next: push on approval, then the close-out
(NuGet re-check, archive `feature.md`, remove `plan/`) and the PR. Not tried against a real MongoDB: the first-access
creation follows from Tharga.MongoDB's code (2.21.1), not from a run.
