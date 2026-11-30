# Feature: claims over Azure SignalR

Closes Tharga/Team#595 and Tharga/Team#596. One PR, `fix/claims-over-azure-signalr`.

## Goal

A Blazor Server host behind Azure SignalR Service works for any user, whatever the number of scopes they hold,
in or out of an access simulation. The size of the client access token stops depending on how many scopes a user
holds.

## Root cause

The library keeps derived authorization state where transports copy it: one claim per team scope and per system
scope on the principal, and the resolved scope list of a simulation in the `access_simulation` cookie, which is
stamped onto the principal as a claim. It relies on `IClaimsTransformation` rebuilding that state at every HTTP
boundary. Azure SignalR breaks both assumptions: it copies every claim into an access token capped at 4 KB, and the
app server sees only the token's claims, with no cookies and no claims transformation. A demo carries the scope list
twice, the second copy base64 inside base64.

## Fix

Carry inputs, never derived results, and derive on the server at the connection boundary:

- **#596:** the simulation cookie records its target (access level, role names, hand-ticked scopes, or demo), not
  the resolved scope set. The claims path resolves it through the same composition a member's claims use.
- **#595:** a transport filter strips the team-derived claims and system scopes from what Azure SignalR copies, and
  the server rebuilds them when a connection opens, through the code the HTTP path uses.

## Scope

In:
- Compact simulation cookie for every simulation kind, reading cookies written before the change.
- `TeamClaims.ForTransport(ClaimsPrincipal)` for the host's Azure SignalR `ClaimsProvider`.
- Server-side rebuild of the team claims when a circuit starts or reconnects, and when a host hub connects.
- Docs, tests.

Out:
- How scopes are checked. Claims stay the source for `TeamScopeGate`, `AuthorizeView` and the scope proxies.
- A reference to the Azure SignalR SDK. The host wires the filter with one line.
- A public rebuild service. Internal until a consumer needs it (decided 2026-11-30).

## Decisions

- One PR for both issues (2026-11-30, user).
- The rebuild service is internal; hosts get the filter and the hook (2026-11-30, default taken, user may revisit).
- A composed simulation's label names the level and roles and counts the extra scopes ("Administrator + Editor + 3
  scopes") instead of listing them, so it does not grow. New audit entries read that way (2026-11-30, default taken,
  user may revisit).

## Acceptance criteria

- Transport filter plus rebuild gives the same claims as the HTTP transformation for: a member, a consent-only
  Administrator, a suspended member, a user who left the team, and an active simulation of every kind.
- The size of the `access_simulation` cookie and claim does not grow with the scopes the caller holds or with how
  far a role expands. A test pins it.
- The transport claim set for a maximal user (every scope, every system role) with demo mode on serializes well
  under 4 KB. A test asserts under 2 KB.
- A principal that did not come through the filter costs no extra store reads (counting fake store).
- A rebuild on a second instance (separate service provider, no shared memory, same store) gives the same claims.
- A marked principal that reaches a component without being rebuilt fails loudly, naming what is missing, rather
  than presenting as "no access".
- An edited cookie still cannot add access.
- The rebuild works whether claim revalidation is on or off.

## Done when

All criteria are met, tests pass on net10.0 and net11.0, docs are updated, and the change is verified on a real
Azure SignalR instance with two app instances.
