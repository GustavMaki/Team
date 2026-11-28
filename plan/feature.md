# Feature: Create team in the selector's dropdown (Tharga/Team#580)

## Goal

`TeamSelector` can keep a **Create team** entry in its dropdown for callers who already have teams, below the
list of teams. Today it offers creation only to a caller who belongs to no team, so a host whose team page shows
one team (`TeamMembersView`, or `TeamComponent` with `ShowSelectedTeamOnly`) has no natural place left for it.

## Scope

- New public enum `CreateTeamLinkMode { WhenNoTeams, Always, Never }` and a `TeamSelector` parameter
  `CreateTeamLink`, default `WhenNoTeams` (today's behaviour).
- `ShowCreateTeamLink` stays, alongside. `false` turns the link and the entry off whatever `CreateTeamLink`
  says, so a host that set it keeps what it has.
- With `Always`:
  - the dropdown ends with the entry: a divider above it, icon `add`, text `TeamMenuText.CreateTeam` (the key
    the teamless link already uses);
  - a caller with exactly one team, already selected, gets the picker instead of the plain team name, so the
    entry has somewhere to live;
  - a caller with no team sees the link as today.
- The entry does what the link does: `CreateTeamRequested` first, then `ThargaBlazorOptions.CreateTeamPath`,
  then `/team`. Clicking it closes the open list first. The navigating variant stays a real link (`href`).
- Still gated on `AllowTeamCreation`. Presentation only, as `ShowCreateTeamLink` is.
- The sample's top bar uses `Always`, so it can be seen running.

Out of scope: `TeamComponent` and `CreateTeamButton` (unchanged); any host-supplied entries in the dropdown.

## Acceptance criteria

- With no parameter set, the selector renders exactly as before, in every team-count state.
- `Always` + creation allowed + one or more teams: the entry is in the open list, after the teams.
- `Always` + one selected team: the picker is shown (with the entry), not the plain name.
- `Never`, or `ShowCreateTeamLink="false"`: no link and no entry, also for a teamless caller.
- `AllowTeamCreation = false`: no link and no entry in any mode.
- Clicking the entry invokes `CreateTeamRequested` when set; otherwise it is a link to `CreateTeamPath`, or
  `/team` when none is configured.
- The entry's text resolves through `IThargaTextProvider`.
- Docs: the implementation guide's component table and create-team section, and the Blazor README.
- Full suite green on net10.0 and net11.0.

## Done condition

All of the above, the PR open with `Closes #580`, and the user has said it is done.
