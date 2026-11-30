# Plan: users list sign-in column after paging, sorting and filtering (#594)

## Steps

- [x] 1. NuGet update check: only recorded holds (.NET 11 packages on the net10.0 target, MailKit 5, Swashbuckle 11 on
  net10.0, Serilog.AspNetCore 11 in the sample, Roslyn 4.8 in the analyzer). Nothing to apply.
- [x] 2. Plan confirmed with the user (2026-12-01, proposed in chat; "do #594 after #559 and #569").
- [~] 3. Grid callbacks (`Page`, `Sort`, `Filter`, `FilterCleared`) that redraw the list; comment corrected.
- [ ] 4. Details panel sign-in row from a template shared with the column; the selected user read when pending.
- [ ] 5. bUnit tests: paging, sorting and filtering read the newly visible rows; View reads an unread user once and a
  read one not at all; `FocusUserKey` off the page.
- [ ] 6. Full suite, both targets.
- [ ] 7. Close-out: archive `feature.md` to the Plan directory `done/`, remove `plan/`, final commit
  `fix: users list sign-in methods after paging complete`.

## Decisions

- No new public members, so a patch release.

## Last session

2026-12-01: branch created, plan written. Next: step 3.
