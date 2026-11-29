# Feature: ask whether a caller holds a scope in a team other than the selected one (#567)

## Goal

An HTTP request carries team claims only for the team the shared `selected_team_id` cookie names. With two tabs on
two teams, the cookie follows whichever switched last, so a SignalR hub that authorises a join with
`TeamScopeGate.HasTeamScope(Context.User, scope, teamKey)` refuses the other tab's join to its own team, on every
page load and reconnect, although the caller may read that team. Seen in production: about 1,000 refused joins a
week from one browser.

A host has no public way to ask "may this caller use scope X in team Y?" for a team other than the selected one:
`TeamGrantResolver` and `TeamMembershipClaimsBuilder` are internal, and `TeamAuthorizer.HasTeamScopeAsync` reads
the selected team's claims only.

## Scope

A public service a host can call from a hub (or anywhere it holds a principal):

```csharp
public interface ITeamGrantService
{
    Task<bool> HasTeamScopeAsync(ClaimsPrincipal caller, string scope, string teamKey, CancellationToken cancellationToken = default);
}
```

- Interface in `Tharga.Team` (contracts), implementation in `Tharga.Team.Blazor` next to the claims builder,
  registered by `AddThargaTeamBlazor` with `TryAdd` so a host can replace it.
- Argument order mirrors `TeamScopeGate.HasTeamScope(principal, scope, teamKey)`, so a hub swaps one call for the
  other.

## Behaviour

- **The selected team** (the caller's `TeamKey` claim is `teamKey`): answered from the claims as issued, exactly as
  `TeamScopeGate.HasTeamScope` answers. An access simulation in force there is honoured.
- **Another team:** the same `TeamMembershipClaimsBuilder` the claims transformation uses, so membership,
  suspension, consent and the host's entry guard are decided by the one copy of each rule (architecture rule 2).
  Built from the caller's own claims **with the selected team's claims removed**: consent matches any role claim,
  and `TeamMember` / `Team{Level}` issued for one team must not count as a role towards another (rule 6). The
  classification of those claims is shared with `TeamClaimRevalidator`, not copied.
- A simulation applies only in the team it was started in, so another team is answered from the caller's real
  access.
- **Fails closed:** an unauthenticated caller, an empty scope or team, and an API key asking about any team but its
  own answer false. Keys stay governed by the team context middleware, as the entry guard's docs already say.
- Not activity: the lookup does not count as the caller being active (`recordActivity: false`).
- No cache of its own. The entry guard's answer is already cached per user, session and team, and a refusal is
  audited once per window. A hub that wants more can cache per connection.

## Acceptance criteria

- A member with the scope in a non-selected team: true. Without it, not a member, suspended, or refused by the
  entry guard: false.
- Consented access to a non-selected team: the consented level's scopes.
- A role issued for the selected team does not satisfy another team's consent.
- The selected team answers exactly as `TeamScopeGate.HasTeamScope`, simulation included.
- API key for another team, unauthenticated, empty arguments: false.
- `AddThargaTeamBlazor` registers it; resolves from the container.
- Docs: a section in the implementation guide (next to *Reacting to the selected team*) with the hub example; the
  Blazor README names it.
- Full suite green on net10.0 and net11.0. `MAJOR_MINOR` 4.12 → 4.13.

## Done when

The user has tried it and says it is done; the PR closes #567.
