# Plan: claims over Azure SignalR (#595, #596)

## Steps

- [x] 0. Branch `fix/claims-over-azure-signalr` from master; NuGet check.
  - Nothing to apply. Every newer package is a recorded hold: net10.0 `Microsoft.*`/`System.*`/`Microsoft.Extensions.AI*`
    stay on 10.x (.NET 11 rule), MailKit 5 (#469), Swashbuckle 11 on net10.0 (Microsoft.OpenApi 3), Serilog.AspNetCore 11
    in the sample (app stays on .NET 10), Roslyn 4.8 in the analyzer (oldest supported compiler). No `chore(deps)` commit.
- [~] 1. Spike, which decides step 7: can a global hub filter replace the connection's user when it connects
  (`IConnectionUserFeature`), and do Blazor's circuit start and reconnect take their user from it? Yes: one hook covers
  circuits, reconnects, host hubs and hub-method `[Authorize]`. No: wrap the circuit provider's `SetAuthenticationState`
  and give hubs an accessor. Record the outcome here.

### Phase A: #596, the simulation records its target

- [ ] 2. `AccessSimulation` carries the target (access level, role names, hand-ticked scopes; demo keeps every team scope).
  The claims path resolves it through `TeamGrantResolver.ResolveScopesAsync` before `AccessSimulationFilter`, which stays
  synchronous and subtractive. Old cookies read as before: their stored list plus the level's scopes is the same set.
- [ ] 3. A composed label names the level and roles and counts the extra scopes.
- [ ] 4. Tests: cookie size pins, old cookies, forged cookies cannot add, every kind resolves to the scopes it did before.

### Phase B: #595, identity in transport, claims rebuilt on the server

- [ ] 5. Extract the claims issuance core from `TeamServerClaimsTransformation` (enricher, system scopes, membership,
  simulation). The re-entrance guard on `team_id` stays in the transformation. Custom roles read once per build. Duplicate
  claims removed after the enricher, which the rebuild runs again.
- [ ] 6. `TeamClaims.ForTransport(principal)`: keeps identity, app roles, `team_id`, session id and the simulation claim;
  drops team-derived claims and system scopes through `TeamDerivedClaims`; adds a marker claim.
- [ ] 7. The rebuild hook from step 1. Runs only on marked principals, removes the marker, does not depend on
  `ClaimRevalidation.Enabled`. A marked principal seen past the hook fails loudly.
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

2026-11-30: root cause analysed, plan agreed (one PR). Branch created, NuGet checked (nothing to apply). Next: step 1 spike.

## README changes needed at the end

- `Tharga.Team.Blazor` README: Azure SignalR setup (`ClaimsProvider = ctx => TeamClaims.ForTransport(ctx.User)`).
