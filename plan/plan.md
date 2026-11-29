# Plan: leave out the no-access switch, and Invite user without the team header (Tharga/Team#583, #584)

Branch: `feature/no-access-switch-and-members-header` (from master `bfdc9665`, after #582 merged).

## Steps

- [x] 1. NuGet update. `dotnet outdated` lists the same held packages as at #580's close; nothing to apply,
      no `chore(deps)` commit.
- [x] 2. Confirm this plan. Confirmed ("lets go"); version stays 4.11, the suggestion when no choice was given.
- [x] 3. #583: `ShowHideNoAccessSwitch` on `TeamComponent`. The switch and the hide apply only while it is true;
      the remembered value is not read when it is false. Done in `TeamComponent.razor`.
- [x] 4. #584: `ShowTeamActions` and `ShowRequestAccess` on `TeamActionsMenu` (defaults true); `ShowConsentControl`
      and `ShowTeamActions` on `TeamMembersView`, passed down. Done; the consent control is drawn only with
      `ShowConsentControl`, which also feeds the menu's `ShowRequestAccess`.
- [x] 5. Tests (bUnit): switch default and left out, with a remembered "hide"; header defaults, each option alone,
      both off, `ShowHeader = false` still wins, `TeamComponent`'s header unchanged. Done: `TeamPagePartsTests`, 18
      tests; with the members-view and access-filter suites, 46 green on net10.0.
- [~] 6. Docs (`docs:` commit): implementation guide, Blazor README.
- [ ] 7. Version: stays 4.11 (master already has it), so no `build:` commit.
- [ ] 8. Full suite on net10.0 and net11.0.

## Decisions

- Request access follows `ShowConsentControl`, not `ShowTeamActions`, as #584 says.
- `ShowHideNoAccessSwitch = false` ignores a remembered "hide" without clearing it.
- Version: 4.11.0 is not released yet (the release run for #582 waits for approval). Kept at 4.11, so this ships
  with #580 as 4.11.0, provided that run is not approved first; if it is, this needs 4.12.

## Last session

Plan written; waiting for confirmation before any code.
