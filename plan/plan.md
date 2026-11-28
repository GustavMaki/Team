# Plan: Create team in the selector's dropdown (Tharga/Team#580)

Branch: `feature/create-team-in-selector-dropdown` (from master `b2edd9c1`, after #579 merged and 4.10.0 released).

## Steps

- [x] 1. NuGet update. `dotnet outdated` over the whole solution lists only held packages (11.x Microsoft/System
      and Microsoft.Extensions.AI on net10.0, Swashbuckle 11 on net10.0, MailKit 5 (#469), Serilog.AspNetCore 11
      in the sample, Microsoft.CodeAnalysis.CSharp 4.8 in the analyzers). Nothing to apply, so no
      `chore(deps)` commit.
- [x] 2. Confirm this plan. Confirmed with "lets push and create a pr", which also asks for the PR once done.
- [x] 3. Gate. `CreateTeamLinkMode` enum. `TeamSelectorGate`: the mode that applies once `ShowCreateTeamLink`
      is taken into account; the teamless link and the dropdown entry decided from team count, `AllowTeamCreation`
      and the mode; `ShowSelectedTeamName` gives way to the picker when the entry is offered. Existing gate tests
      keep passing unchanged. Done: `EffectiveMode`, a mode overload of `ShowCreateTeamLink` (the bool one
      now goes through it), `ShowCreateTeamEntry`, and an `offersCreateEntry` input on `ShowSelectedTeamName`/`ShowPicker`.
- [x] 4. `TeamSelector`. `CreateTeamLink` parameter; the entry in the dropdown's `FooterTemplate` (divider, `add`
      icon, `TeamMenuText.CreateTeam`); clicking closes the list, then callback, or a link to the path. Done. The
      entry's click stops propagation; Radzen 12.2 moves the open list to the body, so it would not reach the
      dropdown's handler anyway, but before that move it would open the list and cancel the link.
- [x] 5. Tests. Gate unit tests, plus a bUnit suite over the rendered selector: default unchanged, `Always`
      with several teams and with one, `Never`, `ShowCreateTeamLink="false"`, `AllowTeamCreation = false`,
      callback, path, `/team`, and a text provider override. Done: `TeamSelectorCreateTeamEntryGateTests` and
      `TeamSelectorCreateTeamEntryTests` (bUnit); all 92 selector tests green on net10.0.
- [x] 6. Sample: the top bar's `TeamSelector` uses `Always`.
- [x] 7. Docs (`docs:` commit): implementation guide component table and create-team section; Blazor README.
      Done: a "Create team in the selector's list" section in both, with the override sections and parameter table updated.
- [x] 8. Version 4.11 (`build:` commit).
- [x] 9. Full suite on net10.0 and net11.0. 17,574 tests. `TextCoverageTests` caught quoted text in a CSS comment in
      `TeamSelector.razor` (the scanner skips // comments, not /* */); reworded. One Anthropic model-list test timed
      out on net11.0 under load and passes on its own; unrelated to this change.

## Decisions

- `ShowCreateTeamLink` is kept, not replaced: removing a parameter breaks a host's markup. No `[Obsolete]` either,
  so a host building with warnings as errors is not broken by a minor release. `false` wins over any mode.
- One selected team + `Always` shows the picker. Without that, the caller most likely to want a second team, the
  one with a single team, would get no entry at all.
- The entry sits in Radzen's `FooterTemplate`, which renders inside the open list below the items (checked in
  Radzen 12.2.0's `RadzenDropDown.razor`). It is not a fake team in `Data`, which would bind to the selection.

## Last session

All steps done; closing out: NuGet re-check, archive, remove plan/, push, PR.
