# Feature: single-session mode decides "newest" by when the session started

GitHub issue: #571. Branch: `fix/single-session-newest-by-start`. Minor release (planned as 4.10, ships in
4.11.0): one additive public property on `UserSession` and on `UserSessionEntity`.

## Goal

With `SessionLimits.SingleSession`, the session a person started last always wins its team, even when the
identity provider answered the sign-in silently from an older single sign-on, so nobody is signed out as
"you signed in somewhere else" right after signing in.

## Cause

`IUserSessionStore.EnterTeamExclusiveAsync` compares `UserSession.SignedInAt`, which
`UserSessionService.StartSessionAsync` sets to `auth_time ?? issuedUtc ?? now`. `auth_time` is when the
provider last authenticated the person. A silent single sign-on carries the old value, so a session started
now can rank older than one started hours ago, and is ended at once as `NewerSignIn`.

## Scope

- `UserSession.StartedAt`: when the library created the session, in UTC, set to the service's clock for every
  origin. It decides which session is newest.
- `SignedInAt` keeps `auth_time` and stays what a max age counts from.
- The MongoDB store stores `StartedAt` and compares it. A document stored before the change has none and falls
  back to its `SignedInAt`, which is what it was compared by until now.
- The store contract (`IUserSessionStore` docs) and the in-memory store the Blazor tests use say "newest
  started".
- Tests: the service sets it, the store compares and maps it (old documents included), and the issue's
  phone/laptop case through the session evaluator.
- Docs: the implementation guide's session-limits section; the README line if it needs it.

## Out of scope

- How a max age interacts with a silent single sign-on (a re-sign-in after `maxage` carries the same old
  `auth_time`). A separate issue, if confirmed.

## Acceptance criteria

1. A session started later wins its team over a session started earlier, whatever the two `auth_time`s are.
2. A max age still counts from `auth_time` (else issued, else now).
3. Sessions stored before the upgrade keep working and are compared as before among themselves; a new session
   beats an old one started earlier.
4. A tie still goes to the session entering.
5. All tests pass on net10.0 and net11.0; docs describe it.

## Done when

Acceptance criteria met, and the user has tested from the pushed branch and confirmed.
