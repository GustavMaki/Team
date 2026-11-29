# Fix: ActivityTracker keeps the last slot of every page (#566)

## Goal

`ActivityTracker` buffers a page's activity per slot and writes the last one when the circuit closes, in `DisposeAsync`. It
resolves what that write needs (`IUserService`, `ITeamStateService`, `IWorkTimeStore`, `IOptions<ThargaBlazorOptions>`,
`TimeProvider`) from the circuit's `IServiceProvider` at that moment. The scope is being disposed by then and refuses every
lookup, so both writes throw `ObjectDisposedException`, are caught and logged as warnings, and the slot is lost.

- The last slot of every page session is never written: last seen and the work-time record end early for everyone.
- A warning on every page close buries the warnings that need someone (284 on one production app's first day).

## Scope

`Tharga.Team.Blazor/Features/Activity/ActivityTracker.cs` only. No public API changes (the class is internal).

## Fix

Take the services through the constructor instead of `IServiceProvider`, each optional with a `null` default, as the lookups
are optional today. A dependency is created before the tracker, and a scope disposes in reverse order of creation, so the
tracker is disposed while its dependencies are still alive, and nothing is resolved at disposal at all.

No dependency cycle: nothing in the container depends on the tracker (`ActivityWatcher` and `SupportDeskStatus` fetch it
themselves).

## Acceptance criteria

- Disposing the circuit's scope writes the buffered slot: last seen for the user and the member, and the work-time record
  when it is on.
- Nothing is logged at Warning or above on that path.
- Every existing `ActivityTrackerTests` / `WorkTimeTests` case still passes.
- Full suite green on net10.0 and net11.0. A fix, so `MAJOR_MINOR` stays 4.13 and this ships as the next 4.13 patch.

## Done when

The user says it is done; the PR closes #566.
