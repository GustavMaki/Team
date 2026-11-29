# Feature: leave out the no-access switch, and Invite user without the team header (Tharga/Team#583, #584)

## Goal

Two presentation options for a host that builds its own team pages:

- **#583:** `TeamComponent` can leave out the **Hide teams I have no access to** switch and always list every
  team the caller can see.
- **#584:** `TeamMembersView` can show **Invite user** without the team's consent selector and team actions,
  leaving those to a page that lists the teams.

## Scope

### #583, `TeamComponent.ShowHideNoAccessSwitch` (default true)

- False: no switch, and every team the caller can see is listed, whatever "hide" was remembered in local
  storage (`Constants.HideNoAccessTeamsLocalStorageKey`). The remembered value is neither read nor written, so a
  page with the switch keeps its own state.
- True: as today.

### #584, `TeamMembersView.ShowConsentControl` and `ShowTeamActions` (both default true)

- `ShowConsentControl = false`: no consent selector (`TeamConsentControl`), and no **Request access** /
  **Withdraw request** action. The request goes with the consent controls, as the issue says.
- `ShowTeamActions = false`: no icon, rename, transfer, leave or delete. **Invite user** stays. When it is the
  only action left it is a plain button, as `TeamActionsMenu` already draws a single action.
- Both default true, so the header is as today. `ShowHeader = false` still leaves the whole header out.
- Done in `TeamActionsMenu` with two parameters of its own (defaults keep every action), so `TeamComponent`'s
  use of it is unchanged.

Out of scope: the same options on `TeamComponent`'s own team header (not asked for).

## Acceptance criteria

- `ShowHideNoAccessSwitch = false`: no switch, a team without access is listed even when "hide" is remembered,
  and local storage is not read for it. Default: switch and remembered state as today.
- `ShowTeamActions = false`: Invite user only (plus Request access while consent controls are shown), a plain
  button when alone; no icon, rename, transfer, leave or delete.
- `ShowConsentControl = false`: no consent selector and no request access/withdraw; team actions unchanged.
- Defaults: the header renders as before.
- Docs: implementation guide component table and Team UI section; Blazor README.
- Full suite green on net10.0 and net11.0.

## Done condition

All of the above, the PR open with `Closes #583` and `Closes #584`, and the user has said it is done.
