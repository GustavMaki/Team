# Plan: API key create card fits its width (#581) + Tharga.MongoDB 2.22.0

Branch: `feature/api-key-create-card-narrow` (from master at 4.11.0, `53582e7`).

## Steps

- [x] 1. NuGet update: `Tharga.MongoDB` 2.21.1 → 2.22.0 in `Tharga.Team.MongoDB` and `Tharga.Team.Service`.
  Build clean (17 warnings, all already on master). Full suite 17,680 passed, 0 failed, both targets.
  Committed as `chore(deps): nuget update` (`d05d726`). Holds kept, each with its reason in the csproj:
  MailKit 4.18.2 (#469), Microsoft.CodeAnalysis.CSharp 4.8.0 (oldest compiler the SDKs ship),
  Swashbuckle (Microsoft.OpenApi 3), Serilog.AspNetCore 10.0.0 in the Sample. Every other offer is an 11.x
  package for the net10.0 target, which stays on 10.x by rule.
- [x] 2. Decide the create-on-get stopgap from #588: **kept** (user, 2026-11-29). Correct on its own and tested;
  redundant with 2.22.0 but harmless. The follow-up row gets ticked saying so. Approach for the card also
  confirmed: container query with C#-computed thresholds, wrap as the safety net.
- [x] 3. Fixed widths settled in `Framework/ApiKeyCreateCardLayout.cs` (rem): Name 11, Access level 10, Roles 12,
  Scopes 12, Expiry 10, gap 1; Personal 7 and Create 7.5 are estimates (sized by their text). All fields with
  every editor: 75.5rem. One source: markup and thresholds both read these constants.
- [x] 4. Tests first: `ApiKeyCreateCardLayoutTests` (17 cases: thresholds, culture-proof, prerender-safe characters,
  per-field-set modifier, hint choice, catalogue) and `ApiKeyViewCreateCardFitTests` (4: bUnit render of the
  rules and hint, no rules without editors, the row wraps).
- [x] 5. Implemented. Decisions: no scoped `.razor.css`. The rules are a `<style>` the card renders only when it
  has an editor to leave out, so they hold without the host loading the scoped CSS bundle; they avoid `<` and
  quotes (prerendering HTML-encodes text, a `style` element does not decode it), so `max-width: X.49rem`, not
  range syntax. Plain `div`s carry the widths and hide classes, since Radzen's display utility classes would
  beat a `display: none`. The row is a wrapping `RadzenStack`. The row menu's Edit roles & scopes now uses the
  same `ShowScopeEditor` condition as the card, so the hint's promise cannot drift. Three text keys:
  `ScopesLater`, `RolesLater`, `RolesAndScopesLater`.
- [ ] 6. Check in a browser at several widths (Sample app: needs local MongoDB and the user's Entra sign-in).
- [x] 7. Full suite: 17,722 passed, 0 failed, both targets (17,680 before plus the 21 new on each).
- [x] 8. Docs: `docs/articles/implementation-guide.md` component table (also corrected "Edit-Scopes dialog" to the
  row menu's Edit roles & scopes) and `Tharga.Team.Blazor/README.md` API key bullet.
- [ ] 9. Push the branch for the user to try. No PR yet.
- [ ] 10. Close-out: re-run `dotnet outdated`, tick the `Requests.md` follow-up row, remove `plan/`, open the PR
  (`Closes #581`).

## Notes

- `Requests.md` follow-up row (top of `## Follow-up`): "Tharga.Team.MongoDB should upgrade Tharga.MongoDB to
  2.22.0". It also says to remove any `CreateOnGet` stopgap on the user collection; #588 applied it to every
  collection with a unique index and pinned it with `UniqueIndexCreateStrategyTests` in two test projects.

## Last session

2026-11-29: dependency bump, stopgap kept, card implemented with tests and docs, full suite green. Not pushed.
Next: the browser check at several widths (step 6), then push for the user to try.
