# Feature: duplicate Identity rows no longer break sign-in, and cannot arise from a fresh database (Tharga/Team#587)

GitHub issue: #587. Branch: `fix/duplicate-user-identity` (from master `b26e688e`, after #586 merged). The general
cause is Tharga/MongoDB#207; this fixes Team's side without waiting for it.

## Goal

A person's first sign-in on a fresh database cannot leave duplicate user rows behind. When duplicates exist
anyway, sign-in still works for that person, and an operator is told what is wrong and where.

## Cause

`UserServiceRepositoryBase.GetUserAsync` lets concurrent first sign-ins all insert and relies on the unique
`Identity` index to let one win (#65). In Tharga.MongoDB (2.19.2 through 2.21.1), a collection that does not
exist yet gets no index on first access. The first write then assures the index, but marks it assured before
creating it, so concurrent writers go ahead without it. Duplicates land, and the index then fails for good.
After that `UserRepository.GetAsync(identity)` (`GetOneAsync`, `SingleOrDefault`) throws for that person on
every page, and nothing reports it except the index-assurance log.

## Scope

1. **Created on first access.** Every Team collection that declares a unique index overrides
   `CreateCollectionStrategy => CreateStrategy.CreateOnGet`. That covers 22 in `Tharga.Team.MongoDB`, user and
   team collections included, and `ApiKeyRepositoryCollection` in `Tharga.Team.Service`. The collection and its
   indexes are then created inside Tharga.MongoDB's fetch lock on first access, and concurrent callers wait for
   it. A host's subclass of `UserRepositoryCollection` inherits it.
2. **One stable answer.** `UserRepository.GetAsync(identity)` reads every row with the identity. For none or
   one it behaves as today. For more than one it returns the oldest (lowest `_id`, so created first), and logs
   one error per identity per process. The error names the collection and the identity, and says the unique
   index cannot be created until the extra rows are removed.
3. **Told at startup.** A startup check, registered with the user repository, touches the user collection on a
   background task. With scope 1 that creates the collection and its index before the first sign-in. It logs an
   error when the `Identity` index has failed. A failure of the check itself is logged at debug and never stops
   the host, as with the support warm-up.
4. Tests and docs.

## Out of scope

- Removing duplicates automatically. Choosing which row to keep is a data decision; the log points at it.
- A health check. Tharga.MongoDB#207 asks for a failed unique index to show there, for every collection.
- A host's own `IUserRepository`: it reads its own way.

## Acceptance criteria

1. A test fails if a Team collection declares a unique index without creating itself on first access.
2. With two rows for an identity, sign-in returns the oldest; the error is logged once, not on every page.
3. No row, or one row, behaves exactly as before, the #65 race handling included.
4. The startup check logs an error for a failed `Identity` index, nothing when it is fine, and survives an
   unreachable database.
5. All tests pass on net10.0 and net11.0; docs describe it.

## Done when

Acceptance criteria met, and the user has confirmed.
