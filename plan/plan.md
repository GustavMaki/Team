# Plan: ActivityTracker keeps the last slot of every page (#566)

Branch: `fix/activity-tracker-last-slot` (from master `ed2611a`, after #590).

## Steps

- [x] 1. NuGet update: `dotnet outdated --version-lock Major` lists only `Microsoft.CodeAnalysis.CSharp` 4.8.0 (recorded
  hold). No update commit.
- [x] 2. Confirmed #566 on master: `WriteAsync` and `WriteWorkTimeAsync` call `services.GetService<...>()` from
  `DisposeAsync`.
- [x] 3. Reproducing tests, written ahead of the plan confirmation (noted to the user): one in `ActivityTrackerTests`
  (last seen, nothing logged at Warning) and one in `WorkTimeTests` (the work-time record), each disposing a real scope.
  Both fail on today's code exactly as production does. Existing helpers build the tracker with
  `ActivatorUtilities.CreateInstance` so they keep working after the constructor changes; the other 29 still pass.
- [x] 4. Plan confirmed by the user.
- [x] 5. Fix: constructor injection of `IUserService`, `ITeamStateService`, `IWorkTimeStore`,
  `IOptions<ThargaBlazorOptions>` and `TimeProvider`, all optional; no `IServiceProvider` left in the tracker. The reason
  is in its XML remarks. The 41 tracker, work-time and activity-script tests pass, including the two reproducing ones.
- [x] 6. Full suite: 17,768 passed, 0 failed, both targets (17,764 before plus the 2 new on each). Build: 0 warnings.
- [x] 7. Docs: no change. `docs/articles/user-management.md` (lines 24 and 57) already says the slot is written when the
  circuit closes; that was the intent, and it is now true.
- [ ] 8. Push for the user; close-out; PR (`Closes #566`).

## Last session

2026-11-29: fixed, full suite green, committed. Not pushed. Next: push on the user's word, then close-out and the PR.
