# User management & directory verification

The platform stores a user record for everyone who signs in. This article covers the administration
features built on top of that store: per-user activity tracking (last seen), verifying users against an
external directory (Microsoft Entra ID), listing directory-only users, and deleting users — from the
application and, on explicit opt-in, from the directory.

## Last seen

The user service stamps `LastSeen` on the user record whenever the user makes an authenticated request,
throttled to at most one write per interval (default **15 minutes**, per process). The stamp happens in
the user-resolve path, so it works whether or not a team is selected.

**An open tab alone does not count.** The toolkit re-checks every signed-in circuit on a schedule
(`ClaimRevalidation.Interval`, 30 minutes) to evict a disabled user and refresh team claims. Those checks resolve the
user with `GetCurrentUserAsync(principal, recordActivity: false)`, so a tab left open overnight does not read as seen
all night. Code of your own that reads the user on a schedule should do the same; every ordinary resolve still stamps.
A user service of your own that implements only `GetCurrentUserAsync(principal)` keeps working, and decides for itself
what it records.

**Last seen means last active, from one browser signal.** The sign-in menu (`<LoginDisplay />`) watches the page: while
the tab is visible and the person is using it (pointer, keys, wheel, touch), it reports to the circuit at most once a
minute, and the first use after the page opens is reported at once. The circuit sums those reports into one write per
person per 15-minute slot, written when the slot or the selected team changes and when the circuit closes, and what it
writes is the *last time the person was active in the slot*, for the user and for their membership in the selected team.
Both writes use `$max`, so several tabs and several instances merge into the latest, and an older time never wins. A
short burst of work therefore leaves a trace of when it ended, which the sliding throttle above could not. The
throttled stamp on resolve stays, and records arrival. The same signal is what the support desk's presence follows
(`IActivitySignal`, one per circuit), so presence works on any page rather than only the one hosting
`<SupportDeskStatus />`. A host whose layout has no sign-in menu gets the signal wherever it includes
`<ActivityWatcher />`, or `<SupportDeskStatus />`, which includes one; only the first on a circuit watches.

A caller that is not at a browser, such as an API key or an MCP client, is not seen: last seen means a person at a page.
A custom user or team service takes the signal's time through `IUserService.SetOwnLastSeenAsync` and
`ITeamService.SetOwnMemberLastSeenAsync`, which default to doing nothing; a store written on the team base class
overrides `SetTeamMemberLastSeenAsync(teamKey, userKey, lastSeen)` and should only move the value forward.

### Work time (opt-in)

The same signal can keep a record of when people worked: when they started, when they stopped, where the breaks were and
how long they worked. **It is off by default**, since a record of when somebody worked is personal data; turn it on
once you have decided to keep it and told your people.

```csharp
builder.Services.AddThargaTeamBlazor(o =>
{
    o.WorkTime.Enabled = true;
    o.WorkTime.TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"); // where they work; default UTC
    o.WorkTime.BreakAfter = TimeSpan.FromMinutes(30);                              // idle this long is a break; default 30 minutes
});

builder.Services.AddThargaTeamRepository(o => o.WorkTimeRetention = TimeSpan.FromDays(365)); // optional; default keeps for good
```

- **What is stored:** one document per person, team and day (collection `WorkDay`, `WorkDayCollectionName` to rename it):
  the first and last active minute, and per 15-minute slot a bitmask of the minutes that were active. Written when the
  slot ends or the circuit closes, with a bitwise or and `$min`/`$max`, so several tabs and instances merge. **Nothing
  derived is stored**: start, end, breaks and worked time are computed when read, so a different `BreakAfter` applies to
  history too.
- **The day is cut in `WorkTime.TimeZone`.** Work either side of midnight is two days, and a session never spans two.
  Changing the zone does not move what is already recorded; those days keep the cut they were written with.
- **A break is idle time of `BreakAfter` or longer.** A shorter gap is thinking, reading or a phone call, and stays inside
  the session and counts as work, so worked time is longer than the active minutes by exactly those gaps.
- **Only while working in a team:** a person with no selected team has no record, since it is per team.
- **Reading it:** `IWorkTimeService.GetMyDaysAsync(teamKey, from, to)` returns the caller's own days as
  `WorkTimeSummary` (start, end, sessions, breaks, worked time), and `GetMyTrendAsync` adds a range up (days worked,
  average worked, average start and end as the local time of day). It takes no user key and needs no scope. Reading
  somebody else's work time is not offered. The computation is a pure function, `WorkTimeReport.Summarize` and
  `WorkTimeReport.Trend`, over the `WorkDay` an `IWorkTimeStore` returns, for a host that keeps it elsewhere.
- **No browser, no work time:** an API key or an MCP client records nothing.
- **`WorkTimeRetention`** drops a day that long after its last activity, through an expiry index made with the other
  indexes. It is read when the index is made, so changing it on a database that already has the index needs the old
  `Last_ttl` index dropped.

**Last seen is not session activity.** With [session limits](implementation-guide.md#session-limits) on, each sign-in
also has a server-side session with its own activity stamp, per session rather than per user, written at most once a
minute and including what the person does inside a circuit, which the page reports. That stamp is what an idle timeout
counts from; `LastSeen` is the coarse, per-user figure the user list shows, and neither moves the other.

Tracking is **opt-in by entity shape**: declare the property on your user entity and the toolkit starts
writing it — leave it off and nothing is written.

```csharp
public record UserEntity : EntityBase, IUser
{
    public required string Key { get; init; }
    public required string Identity { get; init; }
    public required string EMail { get; init; }
    public string Name { get; init; }

    public DateTime? LastSeen { get; init; }     // opt-in: last authenticated activity
    public string DirectoryId { get; init; }     // opt-in: Entra object id (oid)
}
```

To change the stamp interval, override the virtual on your user service:

```csharp
public class UserService : UserServiceRepositoryBase<UserEntity>
{
    protected override TimeSpan? LastSeenStampInterval => TimeSpan.FromMinutes(5);
    // TimeSpan.Zero stamps every resolve; null disables stamping entirely.
}
```

The users admin list (`<UsersView />` → Users tab) shows a **Last seen** column. This is distinct from
the per-team-member `LastSeen`, which tracks when a member was last active in that one team. A user who has never
made an authenticated request reads as **Never** rather than blank — "we have no value" and "this has
never happened" are different answers on a list whose purpose is finding dormant accounts.

The users, teams and directory-only grids show a paging summary under the table, such as "42 users, page 1 of 5". The wording comes from `IThargaTextProvider` and can be translated: `team.usersList.pagingSummary`, `team.teamsList.pagingSummary` and `team.directoryOnly.pagingSummary`. Each is a format with `{0}` for the current page, `{1}` for the page count and `{2}` for the number of rows, for example `{2} användare, sida {0} av {1}`.

The same list shows a **Teams** count per user, with the memberships behind it. How much it counts depends
on the caller's own visibility: without the `teams:read` system scope it counts only teams the caller
belongs to, so a user whose teams the caller shares none of reads as **0**. Grant `teams:read` — see
[cross-team visibility](implementation-guide.md#cross-team-visibility-for-oversight-roles) — and the count
covers every team, matching the Teams tab of the same component.

## Directory linking (`DirectoryId`)

Directory operations resolve the user by the Entra object id (`oid`). The toolkit captures it two ways:

- **New users** — populate it in `CreateUserEntityAsync` from the sign-in claims:

  ```csharp
  protected override Task<UserEntity> CreateUserEntityAsync(ClaimsPrincipal principal, string identity)
      => Task.FromResult(new UserEntity
      {
          Key = ...,
          Identity = identity,
          EMail = principal.GetEmail(),
          Name = principal.GetDisplayName(),
          DirectoryId = principal.GetDirectoryId()   // the oid claim, either raw or .NET-mapped
      });
  ```

- **Existing users** — backfilled automatically from the `oid` claim on their next authenticated visit,
  and by directory verification: when a user without a stored id is matched by email, the found object
  id is persisted (relink).

## Registering Microsoft Entra ID as the directory

Install **Tharga.Team.Entra** and register it; configuration is read from the same `AzureAd` section
the platform sign-in uses:

```csharp
builder.Services.AddThargaEntraUserDirectory(builder.Configuration);
```

App-only Graph authentication needs a client secret (or any `Azure.Core.TokenCredential` — certificate,
managed identity):

```csharp
// dotnet user-secrets set "AzureAd:ClientSecret" "<secret>"
builder.Services.AddThargaEntraUserDirectory(builder.Configuration, o =>
{
    // o.Credential = new ManagedIdentityCredential();   // instead of a secret
});
```

Grant the app registration **application** permissions in Entra, with admin consent:

| Feature | Graph permission |
|---|---|
| Verify users, list directory-only users, read sign-in identities | `User.Read.All` |
| Delete users from Entra | `User.ReadWrite.All` |

### Reading a user's sign-in identities

`IUserIdentityDirectory.GetIdentitiesAsync(directoryId)` returns the user's sign-in identities as
`DirectoryUserIdentity(SignInType, Issuer, IssuerAssignedId)` — for Entra, the Graph `identities`
collection. A user federated through a custom OIDC provider carries one with `SignInType == "federated"`,
the provider as `Issuer` and the upstream subject as `IssuerAssignedId`, which is what links the
directory user to an identity in another system. `AddThargaEntraUserDirectory` registers it; an unknown
directory id throws `InvalidOperationException`. It is unchecked, so call it only from code that has
already authorized the caller.

`GetIdentitiesByIdsAsync(directoryIds)` reads several users at once and returns one
`DirectoryUserIdentities(DirectoryId, Identities)` per id the directory knows; unknown ids are left out
rather than failing the read. Entra answers it with one Graph request per 15 ids
(`GET /users?$filter=id in (...)&$select=id,identities`). A custom `IUserIdentityDirectory` gets a default
implementation that calls `GetIdentitiesAsync` once per id, so it keeps working unchanged; override it if
your directory can read many users in one request.

For administration UI, use the gated `IUserManagementService.GetSignInIdentitiesAsync(userKeys)` instead.
It requires `users:manage`, maps your user keys to directory ids, makes one batch read and returns
`UserSignInIdentities(UserKey, Identities)`. Users with no directory id are left out.

### Showing how users sign in

When an `IUserIdentityDirectory` is registered (`AddThargaEntraUserDirectory` registers one), `UsersView`
shows a **Sign-in** column to holders of `users:manage`, with one chip per way the user signs in. Only the
rows on the visible page are read, in a single directory call, so the cost does not grow with the number
of users; moving to another page, sorting or filtering reads the rows that come into view. The details panel
(**View**) shows the same, reading that one user when the list has not. A user with no directory link shows *Not linked*. A directory failure marks the column
*Unavailable*, with the error in the tooltip, and leaves the rest of the grid working.

The directory reports identities in its own terms, a sign-in type and an issuer. Name them from your host:

```csharp
builder.AddThargaTeam(o =>
{
    o.Blazor.SignInMethods.Add(identity => identity.Issuer == "https://broker.example/"
        ? new SignInMethod("e-ID", iconUrl: "/images/eid.svg")
        : null);
});
```

Mappings are tried in the order added, and the first that returns a `SignInMethod` wins. Return `null`
for an identity a mapping does not recognise. Identities no mapping claims fall back:

| Sign-in type | Shown as |
|---|---|
| `federated` | The issuer's host name (e.g. `broker.example`) |
| `emailAddress` | *Email* |
| `userName` | *Username* |
| `userPrincipalName` | Hidden; set `o.Blazor.SignInMethods.ShowUserPrincipalName = true` to show it as *Account* |
| anything else | The sign-in type itself |

Entra gives every user a `userPrincipalName` identity, which is why it is hidden by default: it says
nothing about how the user actually signs in. A mapping that throws is treated as not matching. Chips
with the same label are shown once.

### Filtering by how users sign in

Above the grid, **Filter by sign-in method** finds the users who do, or do not, sign in with a method — everyone
without e-ID, say — using the labels above, and the users with no directory link.

- **Not linked** is available at once; it needs no directory call.
- **Signs in with …** and **Does not sign in with …** need every user's methods, which the column deliberately does
  not read. Until they are read, the filter offers only *Not linked* and a **Read how everyone signs in** button.
  Pressing it asks the directory about every linked user, 50 at a time (Entra answers each batch with one Graph
  request per 15 users), with progress and a **Cancel**. The cost is paid only when someone asks for it, and what
  was read is kept while the page is open. It grows with the number of linked users, so a large directory takes a
  while.
- **A failure or a cancel stops the reading** and keeps the batches already read; pressing the button again
  continues with the users still unread.
- **Only users who were read are matched.** A user with no directory link, or whose read failed, is never said to
  lack a method — nothing is known about how they sign in. Find the unlinked with *Not linked*; a failed read shows
  on the row as *Unavailable*.

The choices are the methods that exist among the users read, so they follow your mappings and fallbacks. The
filter works with the grid's own column filters, and returns the grid to its first page when changed.

A host with its own `IUserManagementService` implementation shows no sign-in methods until it implements
`GetSignInIdentitiesAsync`. The interface's default returns nothing, so existing implementations still compile.

When no directory service is registered, all directory features (verify actions, the Directory column,
the directory-only tab, the delete-from-directory opt-in) are hidden — the rest of user administration
still works.

### A half-configured directory counts as no directory

Registering `AddThargaEntraUserDirectory` without complete credentials — no `TenantId`, `ClientId` or
`ClientSecret`, and no explicit `Credential` — leaves a directory that cannot answer. **Those same
features stay hidden, exactly as if nothing were registered.** Offering a Verify button that throws on
click is worse than not offering it.

`IUserDirectoryService.IsConfigured` is what reports this. It defaults to `true`, so a custom directory
implementation needs no change; override it if yours can be registered without being usable.

```csharp
// Both are equivalent from the UI's point of view.
var unavailable = provider.GetService<IUserDirectoryService>() is not { IsConfigured: true };
```

> [!NOTE]
> A common cause is Azure AD **B2C**, where the app registration has no `TenantId` key at all — the
> tenant is embedded in `Authority`. Binding the `AzureAd` section then leaves `TenantId` null and the
> directory silently unusable. Set it explicitly via the `configure` callback.

Calling the service directly still throws `InvalidOperationException` naming the three settings, so a
host that bypasses the UI gets a diagnosis rather than a silent failure.

**A half-set configuration warns; an empty one does not.** Only one of the two is a mistake:

| Configuration | Directory features | Log |
|---|---|---|
| No credential field set at all | hidden | silent — reads as a deliberate opt-out |
| Some set, some missing | hidden | **Warning** naming exactly which values are missing |
| A `Credential` supplied, or all three set | available | silent |

Registering the directory in every environment while supplying secrets in only some is a normal shape,
so that stays quiet. Half-filling a credential is not deliberate, and the symptom gives no clue where to
look — so it warns once at startup, naming the missing values.

## The `users:manage` scope

All user administration — **including viewing the users and teams admin lists** — requires the
**`users:manage` system scope** (registered automatically, like `teams:delete`). Grant it by mapping
an app role:

```csharp
o.ConfigureSystemRoles = roles =>
{
    roles.Map("Developer", SystemUserScopes.Manage);
};
```

Authorization is enforced in the service layer by decorators over `IUserManagementService` **and
`IUserService` itself**, so the same rules protect the Blazor circuit and any consumer REST endpoint:

- **Self-service passes for any authenticated caller** — resolving the current user, the
  invitation-accept name seeding, and setting one's *own* display name.
- **Co-members pass for any authenticated caller** — `IUserService.GetTeamMemberUsersAsync()` returns the
  users who share at least one team with the caller, plus the caller. It takes no argument, so the
  visibility set is derived entirely from the caller's own memberships and there is nothing to widen.
- **Everything cross-user requires `users:manage`** — enumerating *all* users, reading a user by key,
  setting another user's name, activity/directory writes, and deletion.

Team access level never grants `users:manage` — it is a *system* scope, mapped from app roles, while
access levels grant only team scopes. The two arrive as different claim types
(`TeamClaimTypes.SystemScope` and `TeamClaimTypes.Scope`), so a team-level grant of a scope name cannot
satisfy a system-wide check even where the same name is registered at both levels.
A team owner is therefore an ordinary caller here, and the
co-member projection is what lets `<TeamComponent />` show member emails, names and avatars without it.
Without that projection a member row falls back to "Unknown" with no email, because accepting an
invitation clears the per-team name override and promotes it to `IUser.Name`.

The `<UsersView />` tabs check the scope up front and render a notice instead of the lists when the
caller lacks it. Still protect the *page* that embeds the component with `[Authorize]` — and note that
Blazor only enforces page-level `[Authorize]` when your router uses `AuthorizeRouteView` (an attribute
on a non-page component does nothing).

## Which scope gates what

Every action on `<UsersView />` is gated by a **system** scope, and deleting a team needs three of them
doing three different jobs. The complete picture:

| Action | Scope(s) | Also needs |
|---|---|---|
| See either tab at all | `users:manage` | — |
| See teams you are not a member of | `users:manage` + `teams:read` | — |
| Delete a team | `users:manage` + `teams:delete` | `teams:read` in practice — see below |
| Delete a user | `users:manage` | never your own row — see below |
| Choose who owns a team | `users:manage` + `teams:set-owner` | the new owner must already be a member |
| Verify a user against the directory | `users:manage` | a **configured** `IUserDirectoryService` |
| The directory-only tab | `users:manage` | a **configured** `IUserDirectoryService` |
| Per-row audit history | `audit:read` | `ShowAuditLogButton="true"` |

**You cannot delete your own account, whatever you hold.** The Delete action is disabled on the
signed-in caller's own row and labelled *"Delete (this is you)"*. Deleting yourself drops your user
record and, through `RemoveUserFromAllTeamsAsync`, your membership of every team — while your session
continues holding claims that no longer correspond to anything. An administrator who genuinely should go
needs another administrator to remove them, which also guarantees somebody is left holding
`users:manage`. It is the same class of guard as refusing to demote a sitting owner, and it is the most
likely way to strand a team with no owner at all: the sole owner of a team is very often the same person
administering users.

**`teams:read` is not required to delete a team, but without it there is usually nothing to delete.**
The Delete action itself is gated on `teams:delete` alone. `teams:read` decides *which teams the grid
lists* — without it the caller sees only teams they belong to, and the point of a cross-team delete is
acting on teams you are not a member of. Grant all three for an operator role.

**All of these must be system grants.** They arrive as `TeamClaimTypes.SystemScope`, while an access
level grants `TeamClaimTypes.Scope`. Registering a scope of the same name at an access level does not
satisfy these checks — see [The `users:manage` scope](#the-usersmanage-scope).

**`teams:read` can arrive two ways**, which is why it is absent from the sample's role mapping:

```csharp
o.Blazor.Consent.GrantTeamsRead = true;                   // adds teams:read on top of the mapping
o.ConfigureSystemRoles = roles =>
{
    roles.Map("Developer", SystemUserScopes.Manage, SystemTeamScopes.Delete);
};
```

Mapping `SystemTeamScopes.Read` directly in `ConfigureSystemRoles` is equivalent; `GrantTeamsRead` is
the consent-flavoured shortcut.

### `ConfigureSystemScopes` does not withhold these from API keys

`ConfigureSystemScopes` is what makes a scope grantable to a **system API key**, and it is easy to read
that as *the* gate. It is not, for these two: `users:manage` and `teams:delete` are **auto-registered**
by the framework, because the admin surfaces need them grantable. Omitting them from
`ConfigureSystemScopes` does **not** withhold them from keys.

If you have written a comment or a test asserting that a system key cannot receive `users:manage` or
`teams:delete` because you left them out of `ConfigureSystemScopes`, that assertion does not hold. Gate
those keys by not granting the scope to the key, rather than by relying on registry contents.

### A known asymmetry: deleting users

Deleting a **team** requires a dedicated `teams:delete` scope on top of `users:manage`. Deleting a
**user** requires `users:manage` alone — there is no `users:delete`.

The asymmetry runs opposite to the blast radius. A user delete removes the user from *every* team,
deletes the record, and can optionally delete the account organization-wide from the directory. So a
role granted `users:manage` purely to *view* the admin lists can also delete every user in the system.
If that is wider than you intend, do not map `users:manage` to a broad support role — map it only to the
role you would trust with user deletion.

## Choosing who owns a team

The platform refuses to grant or revoke `Owner` through `SetMemberRoleAsync`, and `TransferOwnershipAsync`
requires the caller to *be* the current owner. Deleting a user, however, removes them from every team —
owner included. So deleting the wrong person could produce a team nobody could ever own again, and the
only remedy was `teams:delete`.

**Two halves close that: a warning before, and a repair after.**

### Before — the delete dialog names the teams

The confirmation lists the teams the user owns and states that ownership cannot be transferred once they
are gone. Transfer ownership first if those teams are still in use. Available programmatically:

```csharp
var owned = await userManagementService.GetOwnedTeamsAsync(userKey);
```

Deletion is **not refused** for a sole owner. There are legitimate cases — winding up a one-person team —
and the state is now repairable, so the warning is the right weight.

### Choosing who owns a team — `teams:set-owner`

The **`teams:set-owner`** system scope authorizes making any existing member the **sole owner** of a team,
demoting every other owner to `Administrator`. It appears on the Teams tab of `<UsersView />` under a label
that follows the team's current state — **Assign owner**, **Change owner**, or **Reduce to a single owner**.
One operation, three situations:

```csharp
var result = await teamService.SetOwnerAsync<TMember>(teamKey, newOwnerUserKey);
```

| Starting state | What happens | Why you would do it |
|---|---|---|
| No owner | The candidate becomes owner | The owner was deleted — `RemoveUserFromAllTeamsAsync` takes them with everyone else |
| One owner, someone else | The candidate becomes owner; the sitting owner becomes `Administrator` | A handover the owner cannot perform themselves — they have left, or the account is gone |
| Several owners | The candidate keeps or gains `Owner`; **all** the others become `Administrator` | A team synced from a system whose model permits several owners |
| The candidate already owns it alone | Nothing. No write, no audit entry | A sync pass over a team that is already correct |

**A team ends up with exactly one owner.** That is the invariant the operation exists to restore, and it is
structural rather than checked: `SetMemberRoleAsync` refuses to grant or revoke `Owner` in either direction,
so no ordinary path can add a second or remove the last, and this operation always promotes before demoting
— the team is never momentarily ownerless, even if a write fails part-way.

One condition is enforced in the service, not just the UI:

| Condition | Why |
|---|---|
| The new owner is **already a member** | A caller holding this scope is not a member of the team, so without it they could install anyone — including themselves |

Note what is *not* a condition: the current owner count. Refusing on a team that already has an owner would
rule out the two cases this exists for.

It is a **system** scope with no in-team fallback, deliberately unlike `teams:delete`, for two reasons. On an
ownerless team no in-team caller can exist. On a team that has an owner, the in-team caller who should move
ownership *is* the owner, and `TransferOwnershipAsync` is already their path — an in-team fallback here would
let an Administrator depose the owner, which `SetMemberRoleAsync` exists to refuse.

**Both the operation and its refusals are audited**, and the entry names every owner demoted, not just the
one promoted. A call that changed nothing writes no entry at all, so a sync running on a schedule does not
bury the real events.

`SetOwnerResult` tells the two empty cases apart: `Changed` is false only when nothing was written, while
`DemotedOwnerKeys` is empty both for a no-op *and* for a genuine repair of an ownerless team.

Invited members are not offered as candidates. They have not accepted, so making one owner would hand the
team to somebody who may never arrive.

> **Renamed in 3.14, and the capability changed with it.** Through 3.9.0–3.13.0 this was
> **`teams:assign-owner`**, and it refused outright on a team that already had an owner — it repaired
> ownerless teams and nothing else. `teams:set-owner` can depose a sitting owner, which is the point, so the
> grant was renamed rather than widened in place: a host that granted the old string does not silently
> acquire the larger capability. **The old name now authorizes nothing.** Remap it — anyone who still holds
> it is refused at the point of use, with nothing to say why.
>
> `AssignOwnerAsync` is removed. `SetOwnerAsync` covers everything it did.

## Where names are edited

A user has one **root name** (`IUser.Name`), shared everywhere, and optionally a **per-team override**
(`ITeamMember.Name`) that applies only inside one team. Each is edited on exactly one surface:

| Surface | Edits | Who |
|---|---|---|
| `<UserProfileView />` (profile page) | root name | the user, for themselves |
| `<UsersView />` (users page) | root name | a holder of `users:manage` |
| `<TeamComponent />` (team page) | per-team override only | a holder of `member:manage` **on the selected team** |

### Writing the name back to the directory

By default a rename stays in this application. Writing it to the external directory as well takes two
things: the host allows it with **`o.Blazor.WriteNameToDirectory = true`**, and the caller asks for it on that
rename.

```csharp
var result = await userManagementService.SetUserNameAsync(userKey, "Real Name", writeToDirectory: true);
// result.DirectoryUpdated, result.DirectoryError
```

| Situation | Result |
|---|---|
| `writeToDirectory: false` | Local write only, whatever the option says. `DirectoryUpdated: false`, no error |
| `writeToDirectory: true`, and the option off, no directory registered, the user not linked, or a placeholder name | **Refused before anything changes** — nothing is written here or there |
| Directory write succeeded | `DirectoryUpdated: true` |
| Directory write failed | `DirectoryError` set. **The local write is not rolled back** |

On the Users page the choice is a box in the rename dialog, **Also update the name in Entra**, shown only when
the option is on and the user was found in the directory, and confirmed before anything is written. It starts
ticked when the directory holds no real name (`unknown` or nothing) and there is one here to give it, and
unticked otherwise.

**Self-service renaming is never pushed**: a user editing their own display name here should not silently
rewrite the organization's directory.

The two writes fail independently on purpose. Coupling them would let a directory outage block renaming a
user in this application, so the UI reports a directory failure as a warning rather than a failed rename
— because the rename did happen.

Which side owns display names is a per-host decision, which is why writing is off by default. A host
federating from a corporate directory wants the directory authoritative; an application that collects no
attributes at sign-up is the opposite case, holding the real name while the directory holds a
placeholder.

> **Changed in this release:** `SetUserNameAsync` used to take no `writeToDirectory` and wrote to the
> directory on every administrative rename whenever the option was on. The option now only allows the write;
> each caller says whether it wants one, and existing calls no longer compile until they do.

The team surface never writes the root name. Submitting a member's displayed name unchanged stores *no*
override, so the row keeps tracking that user's later renames rather than pinning a copy of the name.

Accepting an invitation clears the per-team override and promotes the admin-entered name to `IUser.Name`,
so an accepted member's name and email come from the user record — see the co-member note above.

## Setting a user's email address

A user's address is written when the record is created, from the sign-in claims, and a user whose identity
provider sent none holds the placeholder `unknown`. The address is not only for display: it is where the user's
mail goes, what an invitation to them matches, and what their avatar and fallback name come from. A holder of
`users:manage` sets it with **Change email** in the users grid's row menu, beside Rename, or in code:

```csharp
var result = await userManagementService.SetUserEmailAsync(userKey, "anna.svensson@example.com");
// result.Previous — the address it replaced, or null
```

| | |
|---|---|
| Who | `users:manage` only, **the user's own record included**: an address is where their mail goes and what invitations match, so it is not self-service |
| The address | Trimmed, and one plain address. Empty, a list, `Name <a@b.c>` and `a@b.c (work)` are refused with `ArgumentException`, and nothing is stored |
| The directory | **Never written**, whatever `WriteNameToDirectory` says: the directory's address is usually the organisation's. The dialog says so for a user who is linked |
| Other users | **Not compared.** More than one user may hold the same address, as one person can sign in with more than one identity |
| Mail | **Nothing is sent** to the old or the new address |
| Audit | Feature `user`, action `set-user-email`, with `user.email.old` and `user.email.new` as well as the user key. A refusal is audited as a failure, without the address it was given |

A host that refreshes the profile from trusted sign-ins (below) will have the address set back to the one the
identity provider sends the next time that user signs in. For a host that does not, an address set here stays.

A host with its **own** `IUserService` implements `SetUserEmailAsync(userKey, email)` to opt in. Until it does, the
call throws `NotSupportedException` naming the missing member, rather than reporting an address that was never
set. A service built on `UserServiceRepositoryBase` has it already.

## Keeping name and email current from trusted sign-ins

A user's `Name` and `EMail` are written once, when the record is created on the first sign-in, and never read from
the claims again. That is the right default: an address an administrator set, or a name the user chose on the
profile page, stays. But some sign-ins are a better source than what was stored at creation — typically one through
an identity provider that verifies who the person is — and only the host knows which.

Override `ShouldRefreshProfile` on your user service to say which sign-ins to trust:

```csharp
public class AppUserService : UserServiceRepositoryBase<UserEntity>
{
    private const string VerifiedIssuer = "https://id.example.com/";

    protected override bool ShouldRefreshProfile(ClaimsPrincipal claimsPrincipal)
        => claimsPrincipal.FindFirst("http://schemas.microsoft.com/identity/claims/identityprovider")?.Value
            ?.StartsWith(VerifiedIssuer, StringComparison.OrdinalIgnoreCase) == true;
}
```

When it returns `true`, every resolve compares the sign-in's name and email with the stored user:

- **Only a non-empty value that differs is written.** An absent claim never blanks a stored value.
- **The name comes from name claims only.** A display name falls back to a name guessed from the email address when
  the claims carry none; that guess is never written as the name.
- **Email is compared case-insensitively**, the name exactly; both are trimmed.
- After a write the user's cache entry is dropped, so the next resolve reads the new values, and
  `UserProfileRefreshedEvent` is raised.
- **One attempt per distinct value per user per process.** A store that does not keep the change is not rewritten,
  and its cache dropped, on every request.
- **A failure never fails the sign-in.** It is logged, as the last-seen stamp is.

`UserServiceRepositoryBase` writes through the repository: `SetNameAsync`, and `SetEMailAsync` for the address. A
host repository that implements `IUserRepository` itself must implement `SetEMailAsync`; its default throws
`NotSupportedException` rather than pretending to save. A user service built directly on `UserServiceBase`
overrides `SetUserProfileAsync(userKey, name, email)` — `null` means that value stays unchanged.

Opting in makes the trusted provider the source of truth for those two values: an administrator's change to them
is overwritten by the next trusted sign-in. Leave `ShouldRefreshProfile` alone and nothing changes.

Each refresh is audited under feature `auth` as `user-profile-refreshed` — see [Audit](#audit).

## One person who signs in through two identities

A user is found by their **identity**, the claim the sign-in sends. When a host moves to another identity provider, or
the provider sends a different value for the same person, that person is not found: they are given a **second user** with
the same email address and no teams, while the first keeps the teams. The two are not linked by anything.

- **They are marked.** In the users grid a user whose address another user also holds (compared trimmed and ignoring
  case) carries a *Same email as N other* badge.
- **An administrator links them.** *Link sign-in identity* in the row menu of the user who keeps the teams, or in code:

  ```csharp
  var result = await userManagementService.LinkIdentityAsync(keepUserKey, duplicateUserKey);
  ```

  The duplicate is removed and its sign-in identity moves onto the kept user, so the kept user keeps their key and
  everything held under it (memberships, API keys, history) without anything being moved. It needs `users:manage` and is
  audited under feature `user` as `link-identity`, with both users and both identities.
- **A duplicate that belongs to a team is refused**, and the dialog does not offer it, so nothing is lost: remove its
  memberships first. Its personal system API keys are removed as they are when a user is deleted.
- **Not atomic.** The duplicate goes first, because an identity belongs to one user only. If the second step fails the
  duplicate is gone, it was empty, and the person's next sign-in creates it again and the link can be repeated.

A host with its **own** `IUserService` implements `SetUserIdentityAsync(userKey, identity)`, and a custom `IUserRepository`
`SetIdentityAsync`; until then the call throws `NotSupportedException`. A service built on `UserServiceRepositoryBase` has both.

### Linking at sign-in, when the host chooses

Override `ShouldLinkToExistingUserByEmail` on your user service to have a sign-in that no user holds taken over by the one
existing user with the same email address, instead of being given a new user. Off by default.

```csharp
protected override bool ShouldLinkToExistingUserByEmail(ClaimsPrincipal claimsPrincipal)
    => claimsPrincipal.FindFirst("email_verified")?.Value == "true";
```

**Return `true` only when your provider verifies the address it sends.** Linking on an address nobody checked lets whoever
can register it at the provider sign in as its owner here, with their teams. Only an address held by exactly one user links;
none, or two or more, leaves the sign-in to create a user as before. From then on the user is found by the new identity,
so the old one no longer signs in as them. A failure to link is logged and the sign-in carries on as it always did.

To avoid the duplicate in the first place, see [Which claim identifies a user](implementation-guide.md#which-claim-identifies-a-user).

## Verifying users

- **Per user** — the Verify action on a row checks the directory and shows a badge:
  **Found** (exists, enabled), **Disabled** (exists, account disabled), **Not found** (the stored
  directory id no longer exists — the user was deleted in Entra), **Not linked** (no directory id and
  no email match).
- **Verify all** — sweeps every user, updating badges as results stream in.

Verification by a stored directory id deliberately does **not** fall back to email: a broken link is a
finding, not a lookup miss.

### Names that differ from the directory

Verification also returns the directory's display name (`DirectoryVerificationResult.DirectoryName`). When
a found user's name here differs from it, a **Name differs** badge appears beside the name — its tooltip
gives the directory's name. Clicking it, or **Rename** in the row's menu, opens the rename dialog, which
reads the directory's name afresh and shows it in a frame titled **Entra**, offering both directions:

| In the dialog | Does | Offered when |
|---|---|---|
| **Use this name** | Fills in the directory's name, to be taken here | The directory holds a real name that differs from the one entered |
| **Also update the name in Entra** (below the frame) | Writes the entered name to the directory | `o.Blazor.WriteNameToDirectory` is on and the user was found in the directory. Disabled and unticked while the entered name is empty or the same as the directory's, as after **Use this name**. Ticked from the start when the directory holds no real name |

**Saving asks first whenever the directory is involved**: taking its name here, or writing a name to it. The
confirmation names the change ("Name in Entra: unknown → Ann Larsson") before anything is saved. A
rename that stays here is saved at once, as before.

The same operations are on `IUserManagementService`, both requiring `users:manage` and both audited:

```csharp
var name = await userManagementService.UseDirectoryNameAsync(userKey);                  // take the directory's name
await userManagementService.SetUserNameAsync(userKey, name, writeToDirectory: true);   // write a name there
```

`UseDirectoryNameAsync` reads the directory itself rather than taking a name from the caller, so the audit
entry records a name that really came from there.

**`unknown` is never taken or written.** Entra External ID names an account `unknown` when its sign-up flow
collects no display name, so a directory holding that (in any case) or nothing is treated as having no name:
`UseDirectoryNameAsync` refuses it, the dialog does not offer it, and a row whose two names are both
placeholders is not flagged. `DirectoryNames.IsPlaceholder` and `DirectoryNames.Differ` hold the rule.

The dialog calls the directory **Entra**, the one directory the toolkit ships an adapter for. That word is a
single text, `UserNameDialogText.Directory`, used for the frame's title and in every sentence that names the
directory, so a host with another directory renames it in one place through `IThargaTextProvider`.

## Directory-only users

The **Users in directory only** tab on `<UsersView />` lists users that exist in the directory but have no local
user record — matched by directory id with an email fallback, so pre-existing local users without a
stored `oid` are not falsely reported. Nothing is fetched until you press **Load** (a tenant's
directory can be large); results stream in page by page.

## Suspending instead of deleting

Deletion is final: it removes the user from every team and drops the record. For the ordinary
cases — someone on leave, an account suspected of compromise, a contractor between engagements — there
are three reversible alternatives, each bounded differently.

| To stop | Use | Scope | Reach |
|---|---|---|---|
| A person signing in at all | `IUserManagementService.SetUserDisabledAsync` | `users:manage` | The whole application |
| A person working in **one team** | `ITeamManagementService.SetMemberSuspendedAsync` | `member:manage` on that team | That team only |
| An API key | `IApiKeyManagementService.SetKeyDisabledAsync` | `apikey:manage` | That key |

All three record **when** and **by whom**, are audited under distinct actions in each direction
(`disable`/`enable`, `suspend`/`restore`), and are reversible without losing anything.

### Disabling a user

A disabled user is refused at sign-in **and evicted from a live session** within
`ClaimRevalidation.Interval` — a signed-in user holds a Blazor circuit with claims already issued, so
refusing future sign-ins alone would leave them working indefinitely.

That eviction is deliberately **fail-open**: if the user store cannot be reached, nobody is signed out.
Treating a store failure as "disabled" would sign out every user at once, turning a database blip into an
outage. The check runs again next interval.

Two things it does **not** do:

- **It does not cascade to that user's API keys.** A key is not a session — it is an independent
  credential with its own lifecycle, and disabling a person should not silently retire integrations they
  happen to have minted. Where both must stop, that is two deliberate acts, which is also what keeps each
  reversible on its own.
- **It is not `DirectoryUserStatus.Disabled`.** That means disabled *in the directory* — blocked from the
  organization rather than from this application. The two are independent, can disagree, and appear as
  separate badges on the row.

**Nobody can disable themselves.** An administrator who locks themselves out needs a second
administrator to undo it, and refusing the self-case guarantees somebody is left holding `users:manage`.
The rule is enforced in the service, not only hidden in the UI, because `ActionItems` lets a host inject
a row action that dispatches straight to the handler.

To persist it, declare `DisabledAt`/`DisabledBy` on your user entity and implement
`IUserService.SetUserDisabledAsync`. Both are opt-in by shape, like `Icon` and `DirectoryId`; the
persistence hook **throws** rather than doing nothing when unimplemented, so a containment that was never
applied cannot be reported as success.

### Suspending a team member

Bounded to one team. The member keeps their membership, access level, roles and history, **still sees the
team in the selector**, and holds no scopes in it.

Seeing the team is the point: a membership that silently vanishes is indistinguishable from removal, and
the member cannot tell that it is reversible or who to ask. Place `<SuspendedTeamNotice />` in your
layout to explain it — the toolkit owns no shell, so it cannot take the page over for you. Security does
not depend on that component: no scopes are granted either way, so every `[RequireScope]` refuses.

> **It is not a `MembershipState`.** That was the obvious design and it does the opposite of the
> intent. Stores list a user's teams by filtering `State == MembershipState.Member`, so a suspended
> state would drop the team out of the selector — and that filter lives in your code, not the toolkit's.
> Suspension is `SuspendedAt`/`SuspendedBy` on the member instead, leaving `State` alone, so every
> existing query keeps working untouched.

Two refusals, both in the service:

- **The Owner cannot be suspended**, for the same reason they cannot leave or be demoted — it would leave
  a team whose ownership nobody can transfer, since transfer requires the caller to be the owner.
- **Nobody can suspend themselves.**

**A suspended member can still leave.** `ITeamDirectoryService.LeaveTeamAsync` is the one team operation
carrying no scope, precisely so that holding none does not trap somebody in a team — and it strands
nothing, because the Owner cannot be suspended in the first place. Restoring them afterwards means
re-inviting rather than un-suspending.

And one that came from the field: **an invited member cannot be suspended.** An unaccepted invitation
grants no access, so there is nothing to take away; withdraw the invitation instead.

#### Resolving a member by key: which lookup

This is worth knowing before you write anything that looks up a member, because getting it wrong is what
produced that invited-member bug.

| Call | Answers | Sees invited/rejected |
|---|---|---|
| `GetTeamMemberAsync(teamKey, userKey)` | "Can this user act as a member?" | **Host-dependent** |
| `GetMembersAsync(teamKey)` | "Who is on the roster?" | Always |

`GetTeamMemberAsync` resolves through your store's *"teams this user belongs to"* query. The MongoDB
store filters that on `State == MembershipState.Member`, so a pending invitee comes back null —
indistinguishable from a stranger. A store written differently may return them.

So treat a non-null result as *"has some membership"* and null as *"cannot act as a member"*, and never
as a reliable answer to **which** state someone is in. Anything that must tell the states apart — a
refusal message, a roster count, an admin grid — reads `GetMembersAsync`.

## Deleting users

Requires the **`users:manage`** system scope and nothing further — there is no separate delete scope.
See [A known asymmetry: deleting users](#a-known-asymmetry-deleting-users) before granting it broadly.

The Delete action (or `IUserManagementService.DeleteUserAsync`) always performs the **local** delete:

1. Removes the user from **every** team (any membership state).
2. Deletes the user record.
3. Writes audit entries.

Deleting from the directory is an **explicit opt-in** — a checkbox in the confirm dialog, off by
default — because it removes the account **organization-wide**, not just from your application. Entra
performs a soft delete: an administrator can restore the user for 30 days.

A directory failure never rolls back the local delete; it is reported on the result:

```csharp
var result = await userManagementService.DeleteUserAsync(userKey, deleteFromDirectory: true);
// result.RemovedTeamCount, result.DirectoryDeleted, result.DirectoryError
```

## Reading the admin grids

Both tabs of `<UsersView />` answer operator questions the lists could not previously answer.

**Users tab.** The signed-in user's own row is tinted with a left accent bar, so "which one is me" needs
no scanning. Expanding a row shows three identifiers, each with a copy button, because they answer
different correlation questions:

| Identifier | What it is | Use it for |
|---|---|---|
| **User key** | This application's own id for the user | Database documents, support tickets |
| **Identity** | The authentication subject from the identity provider | Matching a sign-in; stable across name and email changes |
| **Directory id** | The Entra `oid` / Graph object id | Looking the account up in Entra, or a Graph query |

The directory id distinguishes two kinds of absence rather than showing a blank, which would read as
"this user has no directory account":

- **Not stored** — the host's user entity does not declare `DirectoryId`, so none is ever persisted. See
  [Directory linking (`DirectoryId`)](#directory-linking-directoryid) to opt in.
- **Not resolved yet** — the entity does declare it, and this user has not been resolved since. It is
  captured automatically on their next resolve.

**Teams tab.**

| Column | What it tells you |
|---|---|
| Avatar | The team's uploaded icon, or its initials |
| Name | Plus an **Empty** badge when the team has no members at all |
| Owner | The member at `AccessLevel.Owner`, or a **No owner** badge — an ownerless team is a data defect, not a blank |
| Members | Accepted members, with a `+n invited` badge when invitations are still outstanding |
| Last used | The most recent `LastSeen` across the team's members, or **Never** |

**Last used is activity in the team, not sign-in.** `ITeamMember.LastSeen` records when a member was last
active in that team — stamped whenever it is resolved as their selected team, at most once per
`TeamServiceBase.LastSeenStampInterval` (15 minutes by default; override it like the user's own interval) —
so the maximum across members reads as "when anyone last used this team". A team whose members sign in daily
but work in other teams still reads as stale, which is the intended signal.

*Changed in 4.1 (Tharga/Team#317): the member stamp used to be written only when a team was selected, so a
member who never switched teams kept the date they joined, and a single-team member looked inactive.*

The member count deliberately separates accepted members from outstanding invitations: a team showing a
flat "5" may be one member and four abandoned invitations, and that distinction is usually what a decision
to delete the team turns on. `TeamViewModel.MemberCount` keeps its original meaning (every row, accepted
or not) for existing consumers; `ActiveMemberCount` and `InvitedCount` are the split.

Expanding a team row shows the **team key** with a copy button, and each member name links across to that
user on the Users tab. The reverse works too — a team in a user's membership list opens that team.

### Audit history from the team page

`<TeamComponent ShowAuditLogButton="true" />` adds a per-member action opening that member's audit log
**scoped to that team** — both the caller and the team are pinned, so a team administrator sees what one
of their members did inside their own tenant and nothing else.

The action is hidden unless the caller holds `audit:read`, and the two ways of holding it differ:

- **System grant** (`o.ConfigureSystemRoles`) — reads any team's log, so the action appears on every team.
- **Team grant** (an access level) — issued for the *selected* team, so the action appears only there.

No extra configuration is needed for the boundary: the same `audit:read` rule already enforces it
server-side, and this only stops the UI offering what would be refused.

> The pin matches on `CallerIdentity`, which is a display string rather than a stable id (see
> [Reading the admin grids](#reading-the-admin-grids)). If your identity provider puts a display name in
> the name claim rather than the email, the dialog may come up empty even though entries exist.

The same capability exists per API key — `<ApiKeyView ShowAuditLogButton="true" />` and
`<SystemApiKeyView ShowAuditLogButton="true" />` — pinned to `CallerKeyId`, which *is* a stable id, so
that one is exact.

### Audit history per row

Opt in with `<UsersView ShowAuditLogButton="true" />` to add a per-row action on both tabs that opens the
audit log already scoped to that team or user, in a resizable dialog. It is off by default because the
audit log is only queryable once audit storage is configured — see [Audit](#audit).

A team row pins `TeamKey`. A user row pins `CallerIdentity`, because audit entries record the caller's
identity rather than the user record's key.

## Deleting teams

The **Teams** tab of `<UsersView />` offers a Delete action on each row, gated by the `teams:delete`
system scope. It deletes any team irrespective of the caller's membership or access level, and
irrespective of the `AllowTeamCreation` option that governs self-service deletion on `<TeamComponent />`.

**This is the only way to delete a team you do not own.** The in-team path is an Owner act from 3.20.3 —
`team:manage` no longer authorizes deletion — so if operators or team administrators in your product need
to delete teams, `teams:delete` is what to grant them.

**This is deliberately not a consent decision.** Consent governs what a team exposes *inbound* — which
global roles may reach into it and at what access level. Whether an operator may destroy the team is a
different question, so no consent option grants `teams:delete`, and a team that has consented to nothing
is still deletable by a holder of the scope. Contrast `teams:read`, which `Consent.GrantTeamsRead` does
grant, because enumerating teams genuinely is discovery of what has opted in.

Nothing grants `teams:delete` out of the box — map it to the roles that should have it:

```csharp
o.ConfigureSystemRoles = roles =>
{
    roles.Map("Developer", SystemTeamScopes.Delete);
    roles.Map("Administrator", SystemTeamScopes.Delete);
};
```

The scope must be held as a **system** grant. Registering `teams:delete` at an access level would produce
a `TeamClaimTypes.Scope` claim, which never satisfies the system-wide check — the same claim-type split
described under [The `users:manage` scope](#the-usersmanage-scope).

Two capabilities are separate on this surface: viewing the Teams tab requires `users:manage`, deleting a
team requires `teams:delete`. A caller granted only the latter sees no tab; a caller granted only the
former sees the list with no Delete action.

**A third scope decides what is on the list.** Without `teams:read` the grid shows only teams the caller
belongs to, so a `teams:delete` holder sees the Delete action but not the cross-team rows it exists for.
Grant all three — `users:manage`, `teams:read`, `teams:delete` — for an operator who should be able to
delete any team. See [Which scope gates what](#which-scope-gates-what) for the full matrix.

Deleting is confirmed with the team name and its member count, and **cannot be undone** — there is no
soft delete or restore today.

## Audit

User administration is audited under feature `user`: `verify` (with the outcome), `verify-all` (one
summary entry with the processed count), and `delete` (team count, whether the directory user was
deleted, any directory error). The all-team removal inside a delete is additionally audited under
feature `team` as `remove-member-all`. The directory-only listing is a read and is not audited.

A name or email refreshed from a trusted sign-in (see
[Keeping name and email current from trusted sign-ins](#keeping-name-and-email-current-from-trusted-sign-ins)) is
audited under feature `auth` as `user-profile-refreshed`, with the user as the actor. Its metadata names what
changed (`changed`: `name`, `email` or both) and the resulting `user.email`; the name itself is not copied into the
log.

With [session limits](implementation-guide.md#session-limits) on, the session's events are audited under feature
`auth` too: `signout` when someone signs out, `session-ended` when a session was ended other than by signing out (the
reason in `session.reason`: `MaxAge`, `Idle`, `NewerSignIn`, `Ended`), and `session-superseded`, with the team, for an older
session a newer sign-in of the same person ended. A person ending their other sessions leaves one `session-ended`
entry, reason `Ended`, per session ended, with the team that session was in. Each is written once, by the request that
ended the session. None names the session id, which is a key.

## Custom directory providers

Entra is an implementation of the `IUserDirectoryService` abstraction. To back verification against a
different directory, implement the interface (verify a user, delete by directory id, enumerate users)
and register it:

```csharp
builder.AddThargaTeam(o =>
{
    o.AddUserDirectoryService<MyLdapDirectoryService>();
});
```
