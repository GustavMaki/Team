# Feature: the API key create card fits its width (#581), on Tharga.MongoDB 2.22.0

## Goal

`ApiKeyView`'s create card lays Name, Access level, Roles, Scopes, Expiry date, Personal and Create out in one
horizontal `RadzenStack` with no wrapping. With roles and scope overrides on it needs about 1,170 px, so on a page
beside a side menu the **Create** button runs off behind a horizontal scrollbar.

Bundled: the `Tharga.MongoDB` 2.22.0 follow-up (concurrent first sign-ins no longer duplicate the user).

## Scope

- `ApiKeyView` create card only. `SystemApiKeyView`'s card already wraps (`Wrap="FlexWrap.Wrap"`).
- `Tharga.MongoDB` 2.21.1 → 2.22.0 in `Tharga.Team.MongoDB` and `Tharga.Team.Service`.

## Behaviour wanted (from #581)

1. The card never scrolls sideways.
2. When too narrow it first leaves out the Scopes editor, then the Roles editor. Both can be set after creation
   through **Edit roles & scopes** on the key's row menu, and a short hint says so while one is left out.
3. Still too narrow: the fields wrap onto a further line, with Create last.
4. On by default, since overflow is never wanted. No option.

## Approach (to confirm)

- A wrapper inside the card is a CSS container (`container-type: inline-size`), so the layout follows the card's
  own width, not the window's.
- The fields get fixed widths in the card, so the width each stage needs is known. A small pure function computes
  the two thresholds (leave out Scopes, leave out Roles) from which fields are shown; the component renders them
  as container rules.
- The row always has `flex-wrap: wrap` as the safety net: if an estimate is off, fields wrap rather than scroll.
- A value already picked in an editor that is then left out still applies on Create, as chosen.

## Acceptance criteria

- No horizontal scrollbar on the card at any width (checked in a browser at several widths).
- Scopes is left out first, then Roles, then the fields wrap with Create last.
- The hint shows only while an editor is left out, and names the menu action.
- Tests: the threshold function, the markup (wrapper, wrap, hint keys), the text keys in the catalogue.
- Full suite green on net10.0 and net11.0.
- `Tharga.MongoDB` 2.22.0 in both projects; the `Requests.md` follow-up row ticked with evidence.
- README / docs updated where they describe the create card.

## Done when

The user has tried it from the pushed branch and says it is done; the PR closes #581.
