# Feature: a shared API key names its creator, and a member's roles and scopes can be edited from the row's menu

GitHub issues: #578 and #577, in one PR. Branch: `feature/key-creator-and-member-access-menu`, from `master`.
Minor release: additive public API only (a member on `IApiKey` with a default, a claim type, an overload with a
default, a component parameter and its enum).

## Goal

- **#578.** A host can name the person behind what a shared (team-wide) API key does, as it already can for a
  personal key, so `ApiKeyOwnership.Both` works for a host that must name a person on every write.
- **#577.** A host can keep role and scope-override editing on the member grid without the two wide columns:
  an entry in each member row's menu opens the same two editors in a dialog.

## Scope: #578

- `IApiKey.CreatedByMemberKey`: the member key of the person who created a team key. A default interface member
  returning null, so a host's own key type still compiles. Stored on `ApiKeyEntity`, ignored when null.
- `IApiKeyAdministrationService.CreateKeyAsync` gains an overload with `createdByMemberKey`. Its default forwards
  to the existing method and records none, so a host's own store still compiles. `ApiKeyAdministrationService`
  and the library's two decorators (lifecycle, audit) implement and forward it.
- `ApiKeyManagementService.CreateKeyAsync` records the caller's member key (`TeamClaimTypes.MemberKey`).
  None for a caller with no member context: auto-generated keys, a key created by another key.
- Kept when the key is refreshed, as `CreatedBy` is.
- `TeamClaimTypes.ApiKeyCreator`: set on the principal of a team key that has a creator, personal keys included.

## Scope: #577

- An enum and a parameter on `TeamMembersView` and `TeamComponent` placing role and scope-override editing in
  the grid's columns (default) or in each member row's menu. `ShowRoles` and `ShowScopeOverrides` still decide
  which editors are offered at all.
- In the menu: an **Edit roles & scopes** entry on the rows the column editors would be editable on
  (`team:manage` on the team, not the caller's own row, not the owner), after copy-invite and the audit entries
  and before suspend. Its value is in `MemberActionValues`.
- A dialog with the enabled editors, the same gates as the columns (visible roles, hidden scopes), the inherited
  scopes following the roles chosen, Save and the shared `CancelButton` last, the button row at the bottom.
- Texts through `IThargaTextProvider`, covered by `TextCoverageTests`. The effective-scope (i) tooltip is unchanged.

## Decisions (confirmed 2026-11-28)

1. The creator claim is set whether or not the creator is still in the team. It says who created the key, not
   that they stand behind it, and checking would cost a member lookup on every call of every shared key. A host
   that needs to know checks the membership itself.
2. Personal keys carry the creator claim too (it equals the owner), so a host can read one claim for any key.
3. System keys are out of scope; #578 is about team keys.
4. With the menu placement, a caller who cannot edit does not see a member's roles in the grid; the (i) tooltip
   still shows each scope's origin.
5. Branched from `master`, not from the unpushed #571 branch. Both raise the version to 4.10; whichever merges
   second takes 4.11.

## Out of scope

- A creator for system keys.
- Showing the creator's member name in `ApiKeyView` or the MCP resources.

## Acceptance criteria

1. A team key created by a signed-in member stores their member key, keeps it on refresh, and its principal
   carries `ApiKeyCreator` with it. Keys with no creator carry no such claim.
2. A host's own `IApiKey` type and `IApiKeyAdministrationService` implementation compile unchanged.
3. With the default placement the member grid is unchanged.
4. With the menu placement the two columns are gone, the entry appears on exactly the editable rows when at
   least one editor is offered, and the dialog saves roles and overrides through `ITeamManagementService`.
5. All tests pass on net10.0 and net11.0; docs describe both.

## Done when

Acceptance criteria met, and the user has tested from the pushed branch and confirmed.
