# Feature: the users list reads sign-in methods after paging, sorting and filtering

**Branch:** `fix/users-list-sign-in-paging` (off `master`)
**Started:** 2026-12-01
**Release:** patch (no new public members).
**Closes:** [#594](https://github.com/Tharga/Team/issues/594).

**Tier 2** by `mission.md`: a consumer cannot fix a library component; the only workaround is to make the list redraw
by hand (clicking **View**).

## Root cause

`UsersListView` reads the visible rows' sign-in methods in `OnAfterRenderAsync`. Paging, sorting and filtering are
handled inside the `RadzenDataGrid`, which had no `Page`, `Sort` or `Filter` callback, so they redraw only the grid:
`UsersListView` never renders, and the read for the newly visible rows never starts. The comment on
`LoadVisibleSignInMethodsAsync` claimed all three were covered.

## Scope

- The grid gets `Page`, `Sort`, `Filter` and `FilterCleared` callbacks. Each redraws the list, which starts the existing
  after-render read for the rows now visible. A read already running picks up the new page when it finishes.
- The details panel (**View**) shows the user's sign-in methods, with the same five states as the column (not linked,
  loading, failed, none, the methods), from one shared template. A user the list has not read yet is read on its own;
  one already read is not read again. `FocusUserKey` opening a user off the page is covered the same way.
- The comment on `LoadVisibleSignInMethodsAsync` says what is true.

## Acceptance criteria

- Moving to the second page reads the second page's users; sorting and filtering read the rows that become visible.
- Opening **View** on a user not yet read reads that user once; on one already read, nothing more is read.
- Full suite green on net10.0 and net11.0.

## Done when

The PR is open, `plan/` removed in the close-out commit.
