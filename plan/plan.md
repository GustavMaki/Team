# Plan: a shared API key names its creator (#578), and member roles and scopes from the row's menu (#577)

Decisions and scope: see `feature.md` (confirmed 2026-11-28).

## Steps

- [x] 0. NuGet update, build and full test suite, own `chore(deps): nuget update` commit. The same two updates
      as on the #571 branch: HtmlSanitizer 11.0.26 → 11.0.74, `MsExtensionsAiVersion` 10.11.0 → 10.11.1 on
      net10.0. Everything else `dotnet outdated` lists stays under a recorded hold: 11.x Microsoft/System packages
      on net10.0 (per-framework rule), Swashbuckle on net10.0 (props note), MailKit 5 (#469), Serilog.AspNetCore 11
      in the sample (samples stay on .NET 10), Microsoft.CodeAnalysis.CSharp 4.8 in the analyzers (csproj note).
      Done: the #571 branch's update commit cherry-picked, so the two branches carry the same change. 17,404 tests, all pass.
- [x] 1. #578: `IApiKey.CreatedByMemberKey`, the entity field, the `CreateKeyAsync` overload through the store
      and both decorators, the management service records the caller's member key, kept on refresh, the
      `ApiKeyCreator` claim. Tests: recorded, absent without a member, kept on refresh, claim on shared and
      personal keys, none without a creator, a store without the overload still works.
      Done. Each decorator overload forwards to the same overload on the store, so a host's older store is called as
      before and the existing decorator tests stand. Management-service tests that checked what reached the store now
      check the new overload (an unchanged check of the old one would pass vacuously). 15 new tests in
      `ApiKeyCreatorTests`, including a host's own key type and store written before the creator existed.
- [x] 2. #577: the placement enum and parameter on both components, the menu entry and its value, the dialog,
      texts. Tests: default unchanged, menu placement hides the columns, the entry's gates, the dialog saves and
      cancels, the parameter reaches the view from `TeamComponent`, text coverage, button order.
      Done: `RolesAndScopesPlacement` (Columns, Menu), `MemberRolesAndScopesDialog`, value `edit-roles-scopes`, four texts.
      The dialog closes with only what changed, so an untouched editor saves and audits nothing; a failed save is
      notified, not thrown. The entry is the first management action, so it is the primary half on a member's row.
      16 new tests in `MemberRolesAndScopesTests`; the routing set, text coverage and button order pick up the rest.
- [x] 3. Docs: README(s), implementation guide (API keys, team component), the member action values in
      `user-management.md`.
      Done: the guide's API key section has "Who created a shared key", the Team UI section the menu placement, the
      component table the parameter, and both places listing the built-in action values say seven. The Blazor README
      has a short section. `user-management.md` lists no action values, so it needed nothing.
- [x] 4. Version: `MAJOR_MINOR` 4.10 in its own `build:` commit.
      Done. If #571 merges first with 4.10, this goes to 4.11 when master is brought in.
- [~] 5. Full test suite, push the branch for testing (waits for approval).
      17,476 tests on net10.0 and net11.0, 72 more than at step 0: all pass. The same 17 warnings as at step 0.
      Push waits for approval.

## Last session

2026-11-28: plan confirmed, branch created from `master`, steps 0-4 done, full suite green. Next: push for testing on approval,
then the close-out commit and the PR.

## README changes needed at completion

Done in step 3: root README (the seven action values) and the Blazor README (roles and scopes from the row's menu).
