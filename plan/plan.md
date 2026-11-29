# Plan: ITeamGrantService — a caller's scope in a non-selected team (#567)

Branch: `feature/team-scope-for-any-team` (from master `2a6e9ab`, after #589).

## Steps

- [x] 1. NuGet update: `dotnet outdated --version-lock Major` lists only `Microsoft.CodeAnalysis.CSharp` 4.8.0
  (recorded hold). No update commit.
- [x] 2. Read `architecture-v4.md` and the claims path (`TeamServerClaimsTransformation`,
  `TeamMembershipClaimsBuilder`, `TeamGrantResolver`, `TeamEntryEvaluator`, `TeamClaimRevalidator`,
  `TeamScopePolicy`, `TeamScopeGate`). Confirmed #567 still holds on master.
- [x] 3. Design confirmed by the user as proposed: `(caller, scope, teamKey)` order mirroring `TeamScopeGate`;
  interface in Tharga.Team, registered by `AddThargaTeamBlazor`. No Sample demo: tests plus a documented hub
  example.
- [x] 4. Tests first: `TeamGrantServiceTests` (21 cases): selected team answers from the issued claims (not the
  membership, so a simulation holds) and as `TeamScopeGate`; other team: member with/without the scope, not a
  member, suspended, no team selected, consent, a selected team's role not counting as consent, entry guard asked
  about that team without the selected team's claims and a refusal holding nothing, not recorded as activity; API
  key, unauthenticated, empty arguments; registered by `AddThargaTeamBlazor`, a host's own wins.
- [x] 5. `Framework/TeamDerivedClaims.cs`: `IsTeamDerived` and `SystemScopesOf`, moved out of `TeamClaimRevalidator`,
  which now calls them. Behaviour unchanged (its tests pass).
- [x] 6. `Tharga.Team/ITeamGrantService.cs` (contract, with the hub example in its XML docs) and
  `Tharga.Team.Blazor/Framework/TeamGrantService.cs`, `TryAddScoped` beside the builder. The builder's `BuildAsync`
  gained an optional `CancellationToken`, passed to the entry guard. Decision: strip the selected-team markers
  (`team_id`, the simulation claim) as well as the team-derived claims before building, so a host's entry guard
  asked about another team never sees the selected one.
- [x] 7. Full suite: 17,764 passed, 0 failed, both targets (17,722 before plus the 21 new on each). Build: 0 warnings.
- [x] 8. Docs: implementation guide section *Checking a team other than the selected one (hubs and multiple tabs)*
  after *Reacting to the selected team*; Blazor README's selected-team bullet links it.
- [x] 9. `MAJOR_MINOR` 4.12 → 4.13.
- [~] 10. Push for the user to try; close-out; PR (`Closes #567`).

## Notes

- The Sample app still running from the #581 test does not block building: it runs the Debug outputs, the builds
  here are Release.

## Last session

2026-11-29: design confirmed, implemented with tests and docs, full suite green, committed. Not pushed. Next: push
on the user's word, then close-out and the PR.
