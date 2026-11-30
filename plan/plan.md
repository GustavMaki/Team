# Plan: claims over Azure SignalR (#595, #596)

## Steps

- [x] 0. Branch `fix/claims-over-azure-signalr` from master; NuGet check.
  - Nothing to apply. Every newer package is a recorded hold: net10.0 `Microsoft.*`/`System.*`/`Microsoft.Extensions.AI*`
    stay on 10.x (.NET 11 rule), MailKit 5 (#469), Swashbuckle 11 on net10.0 (Microsoft.OpenApi 3), Serilog.AspNetCore 11
    in the sample (app stays on .NET 10), Roslyn 4.8 in the analyzer (oldest supported compiler). No `chore(deps)` commit.
- [x] 1. Spike, which decides step 7: can a global hub filter replace the connection's user when it connects
  (`IConnectionUserFeature`), and do Blazor's circuit start and reconnect take their user from it?
  - **No hub filter.** `HubConnectionContext.User` reads `IConnectionUserFeature` once and caches it, and the handshake
    reads it (user id provider) before any filter's `OnConnectedAsync`. Replacing the feature afterwards changes nothing.
  - **The circuit provider is the hook.** `ComponentHub.StartCircuit`, `ConnectCircuit` and `ResumeCircuit` all pass
    `Context.User` to `CircuitHost.SetCircuitUser`, which does `GetService<AuthenticationStateProvider>() as
    IHostEnvironmentAuthenticationStateProvider` and calls `SetAuthenticationState`. Re-implementing that interface on our
    provider catches start, reconnect and resume in one place; the library's own `SetAuthenticationState` calls on the
    concrete type are unaffected. Source read on aspnetcore `release/10.0`.
  - **Host hubs get an accessor** that rebuilds once per connection and caches it in `Context.Items`. A hub-method
    `[Authorize]` policy on scopes cannot see the rebuilt claims; document that hubs authorize identity and check scopes
    through the accessor or `ITeamGrantService` (which already rebuilds from the store when `TeamKey` is absent).
  - Under Azure SignalR the connection's user is `ClientConnectionContext.User`, built from the service's open-connection
    message, so the claims are exactly what the token carried.

### Phase A: #596, the simulation records its target

- [x] 2. `AccessSimulation` carries the target (access level, role names, hand-ticked scopes; demo keeps every team scope).
  The claims path resolves it through `TeamGrantResolver.ResolveScopesAsync` before `AccessSimulationFilter`, which stays
  synchronous and subtractive. Old cookies read as before: their stored list plus the level's scopes is the same set.
  - New `AccessSimulation.Roles`; new internal `AccessSimulationResolver` (`CompactAsync` for the cookie, `ResolveAsync`
    for claims). No level composes as `Custom`; named scopes are always kept. `StartAsync` compacts, so a host's own
    simulation is compacted too. `TeamMembershipClaimsBuilder.ResolveSimulationAsync` serves both the transformation and
    the revalidator. The filter keeps every team scope for a demo; `FromDemo()` takes nothing, so `StartDemoAsync` no
    longer resolves the caller's grant.
  - `TenantRoleService.GetEffectiveScopesAsync` no longer reads the team's custom roles when no role is named: saves a
    read for every member without tenant roles, and keeps a simulation without roles read-free.
  - `GetActiveAsync` returns the simulation as stored (its `Scopes` are the named extras); documented. Only `Kind` and
    `Label` are read by the bar, card and indicator.
- [x] 3. A composed label names the level and roles and counts the extra scopes ("Viewer + Editor + 1 scope"). The cookie
  cuts any label to 120 characters.
- [x] 4. Tests: `AccessSimulationTargetTests` (size pins for demo and role expansion, compact form, round trip per kind,
  old cookies per kind, no level as `Custom`, forged target cannot add, demo keeps all, read counts), plus both claims paths
  resolving a level-only cookie. Two test fakes moved from a mocked `IScopeRegistry` answering every level alike to a real
  `ScopeRegistry`, since the simulation now resolves through it. Full suite 17,820 passed on net10.0 and net11.0.

### Phase B: #595, identity in transport, claims rebuilt on the server

- [x] 5. Extract the claims issuance core from `TeamServerClaimsTransformation` (enricher, system scopes, membership,
  simulation). The re-entrance guard on `team_id` stays in the transformation. Custom roles read once per build. Duplicate
  claims removed after the enricher, which the rebuild runs again.
  - New internal `TeamClaimsIssuer` (`AddSystemScopes`, `AddTeamAsync`); the transformation keeps the guard, the enricher
    and the cookie reads. Blazor tests green apart from the probe below.
  - **Changed:** the rebuild does **not** run the host's `ITeamClaimsEnricher` again. It ran on the negotiate request and
    its claims (app roles) survive the transport filter; running it again would duplicate claims and add the host's own
    cost per connection. No dedupe step needed. Document: enricher claims travel in the token.
  - Custom roles: the step-2 `TenantRoleService` change already skips the read when no role is named.
- [x] **Finding, decided 2026-11-30 (user): option A, and its own GitHub issue closed by this PR.** Done:
  `AccessSimulationFilter` records each removed app role as `tharga_simulation_removed_role` (read by nothing that
  authorizes) and `RestoreRemovedRoles` turns them back into roles; used by the revalidator, `TeamGrantService`'s
  other-team check and `AccessSimulationState`'s real-grant lookup, and by the rebuild in step 7. Tests in
  `SimulationConsentReissueTests`, with a source guard that only the filter reads the record. Full suite 17,835 of 17,836;
  the one, `SupportAssistantLimitViewTests.ATeamLimitOfNone_IsKeptAsNone_WhenEdited`, was cancelled under load and passes
  alone (40/40), a known timing-sensitive file (`ee54208`). Issue text to be approved before posting.
- Original finding: every simulation drops the caller's app roles, and consent
  is resolved from app roles. The revalidator rebuilds team claims from the simulated principal, so a caller who reaches a
  team **only through consent** loses that team access at the next revalidation (default 30 minutes) while any simulation is
  active. Pinned by `SimulationConsentReissueTests.TheRevalidator_KeepsTheConsentedAccess` (fails today). #595's rebuild has
  the same input, so under Azure SignalR it would fail at circuit start. Options: (A) the filter keeps dropped app roles
  under their own claim type, read only when claims are re-issued; fixes both. (B) the transformation leaves the
  pre-simulation roles in `HttpContext.Items` and `ForTransport(HttpContext)` puts them back into the token; fixes #595 only.
- [ ] 6. `TeamClaims.ForTransport(principal)`: keeps identity, app roles, `team_id`, session id and the simulation claim;
  drops team-derived claims and system scopes through `TeamDerivedClaims`; adds a marker claim.
- [ ] 7. The rebuild hook from step 1: the circuit provider re-implements
  `IHostEnvironmentAuthenticationStateProvider.SetAuthenticationState` and passes on a task that awaits the rebuild, in a
  fresh scope as the revalidator does. A provider with the hook is registered for Blazor Server whether or not
  `ClaimRevalidation.Enabled`. Host hubs get the per-connection accessor. Runs only on marked principals and removes the
  marker. A marked principal seen past the hook fails loudly.
- [ ] 8. `TeamClaimRevalidator` rebuilds system scopes from the roles when they are missing.
- [ ] 9. Tests: HTTP-versus-rebuild equivalence matrix, second instance, read counting, 4 KB size guard.
- [ ] 10. Count claims builds per page load; decide on skipping membership for the negotiate request.
- [ ] 11. Docs: Azure SignalR section in `docs/articles/implementation-guide.md` next to *Checking a team other than the
  selected one (hubs and multiple tabs)*, README, XML docs.
- [ ] 12. Verify on a real Azure SignalR instance with two app instances (free tier). Needs the user's subscription, or the
  reporting consumer.

### Close-out

- [ ] NuGet re-check, docs review, PR closes #595 and #596, archive `feature.md` to the Plan directory `done/`, remove `plan/`.

## Notes

- Cost: one claims build (user, membership, team custom roles through `ITeamCache`) per connection, only for principals
  that came through the filter. Zero for hosts that do not use it.
- Several instances: the rebuild reads only the token and the shared store, so the instance that answered negotiate and
  the one that hosts the circuit need share nothing. Correctness across instances is the same as the HTTP path's: a shared
  `ITeamCache` or none.

## Last session

2026-11-30: root cause analysed, plan agreed (one PR). Branch created, NuGet checked (nothing to apply). Spike done (hook is
the circuit provider). Phase A (#596) done and committed. Next: step 5, extract the claims issuance core.

## README changes needed at the end

- `Tharga.Team.Blazor` README: Azure SignalR setup (`ClaimsProvider = ctx => TeamClaims.ForTransport(ctx.User)`).

## Release-note items

- The simulation cookie records the target, not its scopes; cookies written before keep working.
- `AccessSimulationState.GetActiveAsync().Scopes` now holds only the scopes named beyond the level and roles.
- A composed simulation's label counts extra scopes instead of naming them; new audit entries read that way.
- `TenantRoleService` reads a team's custom roles only when a role is named.
