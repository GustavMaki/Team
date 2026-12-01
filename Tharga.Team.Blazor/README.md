# Tharga Team Blazor
[![NuGet](https://img.shields.io/nuget/v/Tharga.Team.Blazor)](https://www.nuget.org/packages/Tharga.Team.Blazor)
![Nuget](https://img.shields.io/nuget/dt/Tharga.Team.Blazor)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Team management Blazor components for multi-tenant applications.

> **Hosting:** the components themselves are hosting-agnostic, but **this package is not WebAssembly-clean
> today**. It references `Tharga.Team.Service`, which references `Tharga.MongoDB` and `Swashbuckle.AspNetCore`
> directly — so taking the components also takes the MongoDB driver and the OpenAPI generator. Use it under
> **Blazor Server**. The contracts package, `Tharga.Team`, has no server-side dependencies and is the one a
> browser client can take cleanly. See `docs/articles/architecture.md` for the full reference graph.

## Components

- **Invitation redemption** - `TeamInviteView` is **standalone and route-agnostic**: put it on a page of your own with nothing but `[Authorize]`, and point generated links there with `o.Blazor.InvitePath`. It reads the invite code from the current URL — any route — and falls back to browser storage so the code survives a redirect through login. **Redeeming an invitation and administering a team are different capabilities with different audiences**; `TeamComponent` embeds the view for convenience, so leaving invitations to land on `/team` means whatever gate that page carries becomes the gate on redemption. `InvitePath` covers the invitation email *and* the "Copy invitation link" action — a host can rewrite what its own `ITeamEmailSender` sends, but not what an administrator copies to the clipboard. **An invitation that cannot be answered says why** (3.23.1, Tharga/Team#285): a link that no longer resolves, a team the caller already belongs to, and an expired invitation each have their own message and no join button, shown even without `ShowEmptyMessage` and to a visitor who has not signed in — `ShowEmptyMessage` now governs only the no-code case. The texts are `team.invite.invalidLink`, `team.invite.alreadyMember` and `team.invite.expired` in `TeamInviteViewText`. **Answering an invitation ends that page's business**: accepting selects the team that was joined and navigates to the site root, declining navigates to the same place and changes no selection, and `o.Blazor.HomePath` points both somewhere else when your root is a landing page or the invitation page is one step of a longer flow. *Changed in 3.22 (Tharga/Team#287): accepting used to reload the invitation page and leave the selection alone, so an invitee who already had a team kept it — and `ITeamService.SelectTeamEvent` no longer fires on accept, because the view now makes the selection itself.*
- **Team management** - `TeamSelector`, `TeamComponent`, `TeamDialog`, `InviteUserDialog`, `TeamInviteView`. For a page about one team without the list, use `TeamMembersView` (the team's members, consent and actions; the selected team, or `TeamKey`) and `CreateTeamButton` (the list's "Create new Team" button on its own), and set `ShowAllTeamsSwitch="false"` on `TeamComponent` with `ShowSelectedTeamOnly` to leave the switch to all teams out. `ShowHideNoAccessSwitch="false"` leaves out `TeamComponent`'s **Hide teams I have no access to** switch and lists every team the caller can see. On `TeamMembersView`, `ShowTeamActions="false"` keeps only **Invite user** of the team's actions, and `ShowConsentControl="false"` leaves out the consent selector together with **Request access**. `TeamComponent`'s member list tints the signed-in user's own row (a background highlight with a left accent — no text, so nothing to localize). **Both team surfaces change shape once the list stops being scannable, at the same threshold (`8` by default, since both turn on the same fact):** `TeamSelector` gains a search box (`FilterThreshold`, `AllowFiltering`); its teamless "Create team" link can be hidden with `ShowCreateTeamLink="false"` — **presentation only**, for hosts that want creation reachable from the team page but not advertised in the top bar. `CreateTeamLink="CreateTeamLinkMode.Always"` goes the other way and keeps **Create team** at the end of the list for callers who already have teams (see [below](#create-team-in-the-selectors-list)). To actually prevent creation use `o.Blazor.AllowTeamCreation = false`, which the service enforces as well, and `TeamComponent` switches from expandable cards to a grid with sorting, filtering and paging (`TeamLayout` = `Auto`/`Cards`/`Grid`, `TeamFilterThreshold`, `AllowTeamSorting`, `AllowTeamFiltering`, `AllowTeamPaging`, `TeamPageSize`, `TeamPageSizeOptionsValues`). The grid shows Team (sortable, filterable, default sort), Your access, Consent, Members as `3 (+2)` where two are still invited, and the team actions; the selected row is marked and opens on load. Only the team name sorts and filters — every other column is derived, and a sort control that silently does nothing is worse than none. Consent shows a drop-down only where it can be changed (the selected team) and states the level everywhere else.
- **Selected-team state** - `ITeamStateService` is what a component injects to read the current team or hear about a change. `SelectedTeamChangedEvent` is raised **only when the selection actually changed** — a different team, or the same team renamed — and **its args carry the team**, so a handler should read `e.SelectedTeam` rather than call `GetSelectedTeamAsync()`. That method *resolves* rather than reads: it validates the held team, consults browser local storage, may create your first team and may force a refresh to apply the team's claims, so it is not free to call in a loop. For the value already resolved on this circuit, `TryGetSelectedTeam(out var team)` reads it with no interop, no event and no resolution; `false` means "ask `GetSelectedTeamAsync`", not "no team is selected". `SetSelectedTeamAsync(team, reload: false)` records a selection without the page reload that normally applies its claims — for a caller that is about to navigate itself, so the two do not race. It is a default interface method, so a host with its own `ITeamStateService` keeps compiling and keeps reloading. See [Reacting to the selected team](https://team.tharga.net/articles/implementation-guide.html#reacting-to-the-selected-team). A request's claims cover the selected team only, and every tab shares that selection, so to ask whether a caller holds a scope in **another** team, such as when a SignalR hub authorises a tab's join to its own team, use `ITeamGrantService.HasTeamScopeAsync(user, scope, teamKey)`: it decides that team by the same rules its claims would be issued by (see [Checking a team other than the selected one](https://team.tharga.net/articles/implementation-guide.html#checking-a-team-other-than-the-selected-one-hubs-and-multiple-tabs)).
- **Azure SignalR Service** - behind the service, set `o.ClaimsProvider = context => TeamClaims.ForTransport(context.User)` in `AddAzureSignalR`. The service copies every claim into an access token it refuses past 4 KB, so a user with many scopes could not connect; the filter sends only what the user signed in with, the selected team, the session and the simulation, and the circuit issues the team and system scopes again on the server when it starts, reconnects or resumes. The token no longer grows with the scopes a user holds. Your own hubs read the caller through `ITeamHubUser`, since a hub connection's user cannot be replaced. Requires the authentication state provider `AddThargaTeamBlazor` registers. See [Behind Azure SignalR Service](https://team.tharga.net/articles/implementation-guide.html#behind-azure-signalr-service).
- **API key management** - `ApiKeyView` for team-scoped API keys. Row actions are in a single overflow (`⋮`) **context menu** (copy, show/hide, audit, edit roles & scopes, lock, refresh, delete). On **create or regenerate** the key is shown once in a **reveal dialog** with a copy button and a "shown only once / not stored" warning — required because with `AutoLockKeys` the key is locked immediately. Shows **Created** and **Last used** columns per key (`SystemApiKeyView` shows the same for system keys); the Last used tooltip lists Created / Expiry / **Created by** (falling back to "System" for keys with no recorded creator, e.g. auto-generated). Also shows a **Tags** column (system-set key-value tags, displayed read-only via an `(i)` tooltip). Per-component parameters: `ShowScopeTooltip` (effective-scope `(i)`, default on), `ShowScopeOverrides` (scope-override editor), `ShowRoles` (tenant-role editor), `ShowLastUsed` (Last used column; 60-day expiry warning), `ShowExpiryDatePicker`, `ShowTags` (`bool?` — null = auto-show when any key has tags), `ChipTagKeys`, `ShowAuditLogButton`, `AllowGridSorting` (sort by Name / Last used, default on, Name ascending), `AllowGridFiltering` (case-insensitive Name text filter, default off), `ShowPrivateKeys` (`Mine`/`All`/`None` — include owner-scoped "Personal" keys; default `Mine` since 4.1, and any value but `None` shows a **Personal** checkbox on the create card when `ApiKeyOptions.TeamKeys` allows both kinds) and `AllowPrivilegedAccess` (let Administrator/Owner *see* personal keys when `All`; view-only). `SystemApiKeyView` takes the same `ShowPrivateKeys`, governed by `ApiKeyOptions.SystemKeys`. The create card **never scrolls sideways**: it follows its own width, and when too narrow it first leaves out the Scopes editor, then the Roles editor, with a hint that both can be set through **edit roles & scopes** once the key exists, and narrower still wraps the fields with **Create** last. Every string in both views and the reveal dialog resolves through `IThargaTextProvider` (`team.apiKeys.*`, `team.systemApiKeys.*`, `team.apiKeyReveal.*`). `TeamComponent` shares `ShowScopeTooltip`/`ShowScopeOverrides`/`ShowRoles`; `SystemApiKeyView` uses global **system scopes** (`o.ConfigureSystemScopes`). Access is gated on the `apikey:manage` scope; cross-team access comes from mapping a role to system scopes (`o.ConfigureSystemRoles`), not per-component role parameters. "Last used" writes are throttled by `ApiKeyOptions.LastUsedThrottle` (default 1 min).
- **Scope explorer** - `ScopeView` shows which scopes a member would have: pick an **access level** (single-select bar; Owner/Administrator are merged since they grant the same scopes) and **roles** (multi-select bar), and scopes not granted by the selection are **greyed out**. Defaults to the signed-in member's own access level, roles, and **scope overrides** (overrides are highlighted with a ⭐ and an `Override` badge). Built dynamically from `IScopeRegistry` / `ITenantRoleRegistry`, so it always reflects the live configuration (no hard-coded list). Parameters: `ShowDescription` (default on), `ShowAccessLevelSelector` (default on), `ShowRoles` (default on; the roles bar auto-hides when no tenant roles are configured), `AllowGridSorting` (sort by scope name, default on), `AllowGridFiltering` (case-insensitive name filter, default off). Shows a friendly notice when no scopes are configured.
- **Custom role management** - `TenantRoleManager` lets a team administrator (`team:manage`) create / edit / delete the team's own **runtime-defined custom roles** — each granting a chosen subset of the app-registered scopes — without a code deploy. Requires `o.EnableDynamicRoles = true`. Scopes are picked from `IScopeRegistry` (so a role can never grant an unregistered scope), and the server rejects duplicate names or collisions with code-registered roles. Custom roles then appear alongside code roles in `TeamComponent`'s role picker. See "Dynamic (runtime-defined) tenant roles" below.
- **User management** - `UserProfileView`, `UsersView`.
- **Team mailbox** - `TeamMailAddressView` (the team's address, copy, a retiring address with its date, change after confirming) and `PostmasterView` (mail no team owns, held or archived, as expandable cards like the support mailbox: opening one is the audited open and shows the message in a conversation bubble with its files; route or archive a held mail, restore an archived one; `TimeTemplate`, `ShowTitle`, `RefreshAsync()`). Both depend on contracts only; the services come from `Tharga.Team.Email`'s `AddThargaTeamMailbox`.
- **Mail to users** - `UserMailPreferencesView` ("Mail I receive": the user's choice per category, how often each is sent, and why a required one is always sent; `UserKey` for staff holding `users:manage`), `UserMailHistoryView` (every mail sent to a user and what became of it; `UserKey`, `TimeTemplate`, `PageSize`), `UserMailLogView` (staff holding `users:manage`: every mail sent or attempted, to users and contacts, filtered by kind, result, category, dates, recipient and team; never the mail itself), `UserNoticePreferencesView` (which automatic notices the user receives, at once or in a daily summary; `UserKey`) — the three take `Framed` (default `true`), false leaving the card and title to a tab of the host's own — `UserNoticeTeamDefaultsView` (a team's notice defaults, needing `notices:manage`; `TeamKey`, the selected team by default), `UserMessageComposeView` (staff write to chosen users, needing the `messages:send` system scope: a framed filter of teams and who in them, users added by name whatever it says, and beside them the list of recipients with who turned the category off; a Preview of the mail; `MessageSent`, `UserSearchLimit`, `RecipientPageSize`), `MailPreviewDialog` (a mail as its recipient receives it, in a sandboxed frame; `Preview`, `FileNames`, `RecipientCount`, `ShowAsync(...)`) and `UserMessageLogView` (the sent log with each message's recipients and outcomes; `TimeTemplate`, `PageSize`, `RefreshAsync()`). All depend on contracts only; the services come from `Tharga.Team.Email`'s `AddThargaUserMail`, `AddThargaUserMessages` and `AddThargaUserNotices`. See [Mail to users](https://team.tharga.net/articles/user-mail.html).
- **Mail to contacts** - `ContactMessageComposeView` (placed beside the host's own filter, needing the `contacts:send` system scope: `Addressees` — the host's list, each row with an optional `Detail`, `Reference` and `ExcludedReason` — shown as the service checks it, each address once, who opted out and the rows left out marked and counted; category, subject, formatted text, files, a Preview and a Send that asks first; `MessageSent` hands back every address with where it stands and its references; `RecipientPageSize`) and `ContactMessageLogView` (the messages sent to contacts, and opened every address with what became of it; `TimeTemplate`, `PageSize`, `RecipientPageSize`, `RefreshAsync()`). The service comes from `Tharga.Team.Email`'s `AddThargaContactMessages`. See [Messages to contacts](https://team.tharga.net/articles/contact-messages.html).
- **Support panel** - `SupportPanel`, a right-hand sidebar placed in the host's `RadzenLayout`: help from the assistant or a person beside every page. A rail with a button per channel and the unread count; open, Assistant and Support tabs, new and earlier conversations, and the conversation itself, the same case `SupportCasesView` shows. Resizable, with its open state and width kept per browser; on narrow screens hidden, or with `NarrowScreen="SupportPanelNarrowScreen.Drawer"` a floating button that opens it over the page. The assistant shows when the team is ready for one; `Offered` and an optional `ISupportPanelAvailability` narrow who may be asked.
- **Who is on support** - `SupportDeskStatus`, on the page support works from: each support person is shown to members as Online or Away, or not at all when Hidden, and Online counts only while they are active in support (ten minutes by default). The side panel's Support tab and a conversation with a person on the support page show whether support is online, and tell a member nobody has answered within a minute (`NoAnswerAfter`) that we will get back to them; while support is away, at once. Only for whoever may answer across teams or the cases with no team.
- **What the assistant used** - `SupportAssistantUsageView`, for whoever runs or bills the product: per team, provider and model for a period (this month by default), the answers, declines, service calls and tokens, with a total. Needs `support:usage:read`, and a usage store such as the one `Tharga.Team.MongoDB` registers.
- **How the assistant is doing** - `SupportAssistantFeedbackView`, for the people who build the assistant: across every team, what members asked it for that it had no tool to do (the same thing in several cases as one entry), and the cases with an answer rated not helpful or helpful, each case opening as on the desk. Needs `support:all:read`. Members rate the assistant's answers with thumbs up or down in the panel and on the support page, once the host turns it on (`o.Blazor.Support.RateAnswers = true`). With `o.Blazor.Support.RateConversations = true` the panel also asks how the assistant did in the whole conversation, with an optional comment and a notice on thumbs-down (`SupportPanelText`, `team.support.panel.conversation*`), and the view lists the rated conversations with their comments.
- **Assistant administration** - `SupportAssistantAdminView`, the staff page around the assistant: a **Usage** tab (the usage view above, with a period, a totals line, sorting and a cost column) and a **Configuration** tab, `PlatformAiCatalogueView`, where staff curate the platform's AI providers and models, their prices and the default. The Configuration tab is shown only to a caller holding `support:aicatalogue:manage` and only where `AddThargaSupportPlatformAiCatalogue` is registered; `?tab=configuration` opens it. A **Limits** tab, `SupportAssistantLimitView`, is where staff holding `support:allowance:manage` set the default monthly limit and a limit for single teams. The panel itself shows a progress bar of the team's allowance (`SupportDisplayOptions.ShowAllowance`, on by default), says why when the assistant cannot answer, and offers a team's administrators another model or their own subscription (`SupportRefusalActions`); `SupportPanel.AssistantTop` is where a host places its own content.
- **AI connection** - `SupportAssistantConnectionView`, where a team administrator chooses what the assistant answers the team with, drawn as radio-style cards (`role="radiogroup"`, each card a `button` with `role="radio"` and `aria-checked`) in frames: a card per model the platform offers (its provider, where it is processed and stored, and a link to the chosen model's data processing agreement; see the platform's AI catalogue in the support guide), a card per provider kind the host installed, with the provider's form under the chosen one, and a card for off. The chosen card and frame take the theme's primary colour for border and tint, so they read in the light and the dark theme. Needs `AddThargaSupportAiConnections` from `Tharga.Team.Support`.
- **Support** - `SupportCasesView`, `SupportQueueView`, `SupportUnassignedView` and `SupportAcrossTeamsView`. Since 4.2 their answer boxes take formatting and files, and the staff views show the support address a case came in to, whether each answer was delivered with a **Send again**, and for mail that opened without a team the suggested teams with a one-click assign. Beside each support answer box, `SupportAnswerRouteLine` says where the answer goes (the address it is mailed to and from, or the site, and outside production whether it is redirected or not sent) and a **Preview** opens the mail as it will be received. `SupportUnassignedView` reads like the cases view — expandable cards, `TimeTemplate`, a filter with search under `StorageKey`, `RefreshAsync()` — and carries no heading. An open conversation, in these views and the panel, shows flashing dots while somebody on the other side is writing (`ReportTypingAsync`, `ISupportTypingNotifier`). The assistant's answer shows as the model writes it (`RunAssistantAsync` with an `IProgress<SupportAssistantProgress>`), saying "Working", then "Working 2" once it has gone round the tool loop twice, before its flashing dots; under the answer, what it took is folded: the service calls it made, each with what it was asked for, and the tokens the model reported. `o.Blazor.Support` sets whether answers can be rated (`RateAnswers`, off by default), whether the whole conversation can be (`RateConversations`, off by default) and who sees what they took (`AnswerDetailsShownTo`: `Everyone`, `Support` or `Nobody`). See [Support cases](https://team.tharga.net/articles/support-cases.html).
- **Formatted text** - `RichTextEditor` (a small toolbar; `Value`/`ValueChanged`, `Disabled`, `Label`, `Height`; pasted content is sanitized) and `RichTextView` (`Html`, `Images`, `Class`), the only way the toolkit renders markup, sanitizing whatever it is given. `SupportAttachmentPicker` chooses files within limits; with `Secure="true"` it chooses files only support staff and the member may open, shown only where the support service takes them, and `SupportCaseConversation` and `SupportPanel`'s support tab offer it to members.
- **Text outside components** - `AddThargaTeamBlazor` registers an `ITextResolver` over your `IThargaTextProvider`, so mail the toolkit writes — the unsubscribe footer and page, invitations, notices — translates with the components. A resolver you registered first is kept.
- **Authentication** - `LoginDisplay` with login/logout and team navigation. Since 4.2 `/login` returns to `returnUrl` when it is a path on this site (a single leading `/`, no scheme, no `//` or `/\`, no control characters), and to the root otherwise, so a link such as the unsubscribe page's sign-in leads back where it meant.
- **Session watch** - `SessionWatch`, for [session limits](https://team.tharga.net/articles/implementation-guide.html#session-limits): it reports use of the page so idle time counts what the person does, asks **"Are you still there?"** with a countdown `o.Blazor.Sessions.IdleWarning` before an idle sign-out (1 minute by default; `Zero` asks nobody), and sends every tab to the ended page as soon as the session ends, on this instance or, when the host relays `IUserSessionNotifier`, on any. The tabs of one browser answer together. `LoginDisplay` renders it; a host without `LoginDisplay` places `<SessionWatch />` once in its layout, in an interactive render mode. It renders and loads nothing while sessions are not active, and only the first one on a circuit asks. Wording in `SessionText` (`team.session.idle.*`).
- **Claims augmentation** - `TeamClaimsAuthenticationStateProvider` adds `TeamKey`, `AccessLevel`, role, and scope claims. Compatible with all hosting models.
- **Scope enforcement in the circuit** - `AddThargaTeamBlazor` registers a circuit-aware `ITeamPrincipalAccessor`, so `[RequireScope]` / `[RequireAccessLevel]` on services (registered with `AddScopedWithScopes` / `AddScopedWithAccessLevel`) enforce when called from interactive Blazor Server components, not just from controllers/API.
- **Access simulation** - `AccessSimulationBar` lets a team owner/administrator (`simulation:use`) temporarily view the application as a less privileged user — a member, a tenant role, an access level, or a hand-picked set of scopes. **De-escalation only**: the effective set is always a subset of what the caller genuinely holds, because the mechanism can only remove claims. The picker states up front what a simulation *cannot* show (scopes the caller lacks; a person's system-wide access, which is unknowable), since a silent gap would lead an administrator to grant more access than needed. Actions taken while simulating are still audited as the real person, with `simulation.*` metadata. The bar and the profile card both resolve their wording through `IThargaTextProvider` (`team.simulation.bar.*` and `team.simulation.card.*`), so the banner — including the way out of a simulation — translates with the rest of your UI. Opt in with `o.Blazor.Simulation.Enabled = true` and place `<AccessSimulationBar />` in your layout. Off by default.
- **Audit** - `AuditLogView` for viewing audit logs with charts, filtering, and per-entry failure details (a failure code + reason tooltip on the OK column). An entry written from an interactive Blazor Server page names the person who made it, as one written from a request does.

## Quick Start (recommended)

Use `AddThargaTeam` to register all Tharga.Team services in one call:

```csharp
builder.AddThargaTeam(o =>
{
    o.Blazor.Title = "My App";
    o.Blazor.RegisterTeamService<MyTeamService, MyUserService>();
});

var app = builder.Build();
app.UseThargaTeam();
```

This registers auth (Azure AD + OIDC), API key authentication, Blazor components, and controllers with sensible defaults. See the main [README](../README.md) for the full setup including MongoDB.

## Individual Registration

For partial or custom setups, use the individual methods:

### Authentication

```csharp
builder.AddThargaAuth();   // registers auth services
app.UseThargaAuth();       // maps /login and /logout endpoints
```

Requires an `AzureAd` section in `appsettings.json`:

```json
{
  "AzureAd": {
    "Authority": "https://<tenant>.ciamlogin.com/<domain>",
    "ClientId": "<client-id>",
    "TenantId": "<tenant-id>",
    "CallbackPath": "/signin-oidc"
  }
}
```

### Team management

```csharp
builder.Services.AddThargaTeamBlazor(o =>
{
    o.Title = "My App";
    o.RegisterTeamService<MyTeamService, MyUserService>();
});
```

**UI components:**
- `<LoginDisplay />` — profile menu with Gravatar when authenticated, login button when not. It renders `<SessionWatch />`, which does nothing until a session policy is registered.
- `<UserProfileView />` — displays the user's profile info and authentication claims.

### Roles and scope overrides from the row's menu

`TeamComponent` and `TeamMembersView` edit a member's roles (`ShowRoles`) and scope overrides (`ShowScopeOverrides`) in two grid columns. Set `RolesAndScopesPlacement="RolesAndScopesPlacement.Menu"` to drop the columns and edit both from an **Edit roles & scopes** entry in each member row's menu, which opens them in a dialog. The entry is on the rows the columns would be editable on; the default, `Columns`, is unchanged.

### Per-team role visibility

When `TeamComponent`'s role editor is enabled (`ShowRoles`), it offers every registered tenant role by default. To hide feature-gated roles from teams where the feature is disabled, register an `ITenantRoleVisibilityProvider` (from `Tharga.Team`):

```csharp
public sealed class FeatureGatedRoleVisibility : ITenantRoleVisibilityProvider
{
    public async Task<bool> IsRoleVisibleAsync(string teamKey, string roleName, CancellationToken ct = default)
        => await _features.IsRoleEnabledForTeamAsync(teamKey, roleName, ct);
}

builder.Services.AddSingleton<ITenantRoleVisibilityProvider, FeatureGatedRoleVisibility>();
```

`TeamComponent` filters the editor's role list per team through the provider. Hiding a role is **UI-only**: a role already assigned to a member stays assigned (it is preserved, never pruned, and reappears if the feature is re-enabled) and continues to grant its scopes at runtime. The default provider shows all roles, so this is opt-in and non-breaking. `ApiKeyView` applies the same provider to a team API key's role picker.

### Per-team scope visibility

The scope pickers (`TeamComponent`'s scope overrides with `ShowScopeOverrides`, `ApiKeyView`, and the custom role picker in `TenantRoleManager`) offer every registered scope by default, and `ScopeView` lists every one. To hide the scopes of a feature that is switched off for a team, register an `ITeamScopeVisibilityProvider` (from `Tharga.Team`):

```csharp
public sealed class FeatureGatedScopeVisibility : ITeamScopeVisibilityProvider
{
    public async Task<bool> IsScopeVisibleAsync(string teamKey, string scope, CancellationToken ct = default)
        => await _features.IsScopeEnabledForTeamAsync(teamKey, scope, ct);
}

builder.Services.AddSingleton<ITeamScopeVisibilityProvider, FeatureGatedScopeVisibility>();
```

A hidden scope is not offered, and is left out of the inherited and held scopes the pickers and the scope tooltips show. Like a hidden role it is **UI-only**: a member, key or custom role that already holds the scope keeps it — saving the picker writes it back unchanged — so switching the feature on again restores it. Whether the scope is refused at runtime while the feature is off is up to the application, where it enforces the feature. The default provider shows every scope.

`ScopeView` leaves a hidden scope's row out of the access page altogether, and drops a role from its role bar when every scope the role grants is hidden, because a hidden scope belongs to a feature that doesn't apply to the team. (It deliberately ignores *role* visibility: a hidden role still grants its scopes.) So **refuse a hidden scope at runtime while its feature is off**, or the access page understates what a member holds.

### Dynamic (runtime-defined) tenant roles

Code-registered roles (`o.ConfigureTenantRoles`) are the same for every team and require a deploy to change. **Dynamic tenant roles** let a team administrator define their own roles per team at runtime — for example, org-specific operational roles like Registrar / Case officer / Reader / Archivist — each granting a chosen subset of the app-registered scopes.

Enable the feature, then drop the management component on a `team:manage`-gated page:

```csharp
builder.AddThargaTeam(o =>
{
    o.ConfigureScopes = s => { s.Register("case:read", AccessLevel.Custom); s.Register("case:write", AccessLevel.Custom); /* … */ };
    o.EnableDynamicRoles = true;   // registers the team-aware resolver + enables TenantRoleManager
    // o.DynamicRoleManageScope = "access:manage"; // optional — scope required to manage custom roles (default team:manage)
});
```

```razor
@attribute [Authorize]
<TenantRoleManager />
```

- **Storage & scope** — custom roles live on the team document (per team), created/edited/deleted via `ITeamManagementService.SetTeamCustomRolesAsync`, which requires `team:manage` on the team by default. Set `o.DynamicRoleManageScope` (e.g. `"access:manage"`) to gate custom-role CRUD under a dedicated scope instead — enforced by both the service layer and `TenantRoleManager`. *Assigning* a role to a member remains a `member:manage` operation.
- **No privilege escalation** — a custom role may only grant scopes registered via `o.ConfigureScopes`; the server rejects any unregistered scope, duplicate role names, and names that collide with code-registered roles.
- **Uniform surfacing** — when enabled, a member assigned a custom role receives that role's scopes as claims (server, WASM, and API-key paths). Custom roles also appear alongside code roles in the role pickers of `TeamComponent` (respecting `ITenantRoleVisibilityProvider`) and, with `ShowRoles="true"`, `ApiKeyView` — so a custom role can be assigned to a team API key.
- **Off by default** — with `EnableDynamicRoles = false` (the default) only code roles apply and behaviour is unchanged.

### Create team in the selector's list

`TeamSelector` offers **Create team** only to a caller who belongs to no team. Set `CreateTeamLink="CreateTeamLinkMode.Always"` to also end its list with a **Create team** entry, below the teams, for callers who have teams; a caller with one team then gets the list instead of the team's name. `Never` hides the link and the entry; the default, `WhenNoTeams`, is unchanged. The entry leads where the link does (the overrides below apply to both) and, like the link, is not offered while `AllowTeamCreation` is false.

### Overriding the "Create team" action

By default the **Create team** link in `TeamSelector` (a teamless user's, and the list entry with `CreateTeamLink="CreateTeamLinkMode.Always"`) navigates to `/team`, and the **Create new Team** button (in `TeamComponent`) calls `ITeamManagementService.CreateTeamAsync()` directly. A host that wants team creation to run through its own onboarding flow (collect organization type, working language, seed templates, …) can override where these built-in entry points lead — **without** setting `AllowTeamCreation = false`, which hides the button but also blocks the programmatic create API.

Two override points, evaluated in this order (**callback → path → built-in**):

**1. `CreateTeamPath` (global, declarative).** Point the built-in entry points at your own page:

```csharp
builder.AddThargaTeam(o =>
{
    o.Blazor.CreateTeamPath = "/get-started";   // TeamSelector link + TeamComponent button navigate here
});
```

Your `/get-started` page runs the wizard and calls `CreateTeamAsync()` itself (works because `AllowTeamCreation` stays `true`), then runs onboarding.

**2. `CreateTeamRequested` (per component, imperative).** Handle the create in place — e.g. open a dialog — and skip navigation entirely. Takes precedence over `CreateTeamPath`:

```razor
<TeamSelector CreateTeamRequested="LaunchOnboardingAsync" />
<TeamComponent TMember="MyMember" CreateTeamRequested="LaunchOnboardingAsync" />

@code {
    private async Task LaunchOnboardingAsync()
    {
        var team = await OnboardingWizard.RunAsync();   // your flow: collect info + CreateTeamAsync + seed
        // navigate / refresh as needed
    }
}
```

When neither is set, behavior is unchanged. `CreateTeamPath` is `null` and both `CreateTeamRequested` callbacks are unset by default, so this is additive and non-breaking. Note the override applies to the built-in UI entry points only; teams created programmatically or via `AutoCreateFirstTeam` are unaffected.

### Cross-team visibility for oversight roles

Support and administration roles usually need to see every team, not just the ones they belong to. The
`teams:read` system scope grants **discovery only** — access inside a team still depends on that team's
consent.

```csharp
builder.AddThargaTeam(o =>
{
    // Explicit:
    o.ConfigureSystemRoles = roles => roles.Map("Developer", SystemTeamScopes.Read);

    // Or reuse the consent role list (opt-in, default false):
    o.Blazor.Consent.Roles = ["Developer"];
    o.Blazor.Consent.GrantTeamsRead = true;
});
```

`GrantTeamsRead` defaults to `false` deliberately: `Consent.Roles` means "roles a team may grant access
to", and silently promoting that to a global enumeration privilege would widen access for existing hosts
on upgrade.

**Your team service must be able to list every team.** Oversight mode lists teams from `GetAllTeamsAsync`
instead of from the caller's memberships. The built-in store (`TeamServiceRepositoryBase`) does this. A
service deriving `TeamServiceBase` directly must override `GetAllTeamsInternalAsync`. If it does not, the
call throws `NotSupportedException` naming the member, and startup logs an error as soon as anything can grant
`teams:read` (fatal under `o.Blazor.ThrowOnIncompleteTeamService`). If you see *"You are not member of a
team"* for every user after granting `teams:read`, you are on a release from before this check, and the
missing override is the cause — not your data.

A holder of `teams:read` sees every team in `TeamComponent`, `TeamSelector` and `UsersView` → Teams,
each tagged with a **Not a member** badge where applicable, followed by what that team has consented to —
**No access**, **Partial access** or **Full access**. You can select any team you can see, and the choice is
remembered across visits — but selection grants no access by itself: a non-member gets scopes only where
the team has consented to a role they hold. A team you never chose is never selected for you; when there
is no current or remembered choice, the fallback comes from your own memberships. Enumeration is not
audited; mutations still are.

The Teams tab also shows each team's **owner**, **last used** (the most recent member `LastSeen`, so it
tracks activity *in that team* rather than sign-in anywhere), an accepted-vs-invited split of the member count, and
badges for empty and ownerless teams. Both tabs show the record key with a copy button in the expanded
row and cross-link between a user and their teams. `<UsersView ShowAuditLogButton="true" />` adds an
opt-in per-row audit log, pinned to that team or user.

To link straight to a tab, or to one team or user, bind `SelectedTab` (`Users`, `Teams`, `Directory`) and
set `FocusTeamKey` / `FocusUserKey`. The view stays out of routing, so the host maps them to its own
address:

```razor
@page "/admin/users"
@inject NavigationManager Navigation

<UsersView TMember="TeamMember" SelectedTab="@CurrentTab" SelectedTabChanged="@OnTabChanged" FocusTeamKey="@Team" />

@code {
    [SupplyParameterFromQuery(Name = "tab")] public string Tab { get; set; }
    [SupplyParameterFromQuery(Name = "team")] public string Team { get; set; }

    private UsersViewTab CurrentTab => Enum.TryParse<UsersViewTab>(Tab, true, out var t) ? t : UsersViewTab.Users;

    private void OnTabChanged(UsersViewTab tab) =>
        Navigation.NavigateTo(Navigation.GetUriWithQueryParameter("tab", tab == UsersViewTab.Users ? null : tab.ToString().ToLowerInvariant()), replace: true);
}
```

`/admin/users?tab=teams&team=<key>` then opens the Teams tab with that team expanded. Asking for
`Directory` when that tab is not shown opens Users. Following a team or member link inside the view
raises `SelectedTabChanged` too, so the address stays in step.

With an `IUserIdentityDirectory` registered (the Entra directory registers one), the Users tab also shows
a **Sign-in** column: how each user signs in, as chips, read for the visible page in one directory call (again when
the grid pages, sorts or filters), and in the user's details panel.
Name your identity providers with `o.Blazor.SignInMethods.Add(identity => ... ? new SignInMethod("e-ID") : null)`.
Unmapped federated identities show their issuer's host name.

Deleting a team from `UsersView` → Teams is a separate, stronger privilege: the `teams:delete` system
scope, which **no consent option grants**. Consent decides what a team exposes inbound; it does not
decide who may destroy it. Map it explicitly to the roles that should have it:

```csharp
o.ConfigureSystemRoles = roles =>
{
    roles.Map("Developer", SystemTeamScopes.Delete);
    roles.Map("Administrator", SystemTeamScopes.Delete);
};
```

**Deleting a team takes three scopes, not one.** `users:manage` to reach the surface at all,
`teams:read` to list teams the caller is not a member of, and `teams:delete` for the action itself.
`teams:read` is not required by the delete, but without it the cross-team rows the action exists for are
not on the grid. All three must be **system** grants — a scope of the same name registered at an access
level produces a different claim type and never satisfies these checks.

Deleting a **user** requires `users:manage` alone; there is no `users:delete`. That is the wider
privilege of the two — it removes the user from every team and can optionally delete the directory
account organization-wide — so map `users:manage` only to a role you would trust with that.

Note also that `o.ConfigureSystemScopes` does **not** withhold `users:manage` or `teams:delete` from
system API keys: both are auto-registered because the admin surfaces need them grantable. Omitting them
from `ConfigureSystemScopes` has no effect on what a key may be granted.

Both tabs render row actions as a **split button** and accept the same shape of extension hooks, all
forwarded by the `UsersView` wrapper so a host can extend either tab without composing `UsersListView`
and `TeamsListView` by hand:

| | Users tab | Teams tab |
|---|---|---|
| Item inside the menu | `ActionItems` | `TeamActionItems` |
| Click callback | `ActionInvoked` (`UserRowAction`) | `TeamActionInvoked` (`TeamRowAction`) |
| Control beside the button | `ActionsTemplate` | `TeamActionsTemplate` |
| Drill-down grid | — | `MemberActionsTemplate` |

Clicking the primary button expands the row on both tabs; supplied items dispatch through the callback.

The Users tab's expanded row shows the **user key**, the **identity** (the authentication subject) and
the **directory id** (Entra `oid`), each with a copy button. The directory id distinguishes *not stored*
(the host's user entity does not declare `DirectoryId`) from *not resolved yet* — an empty value would
otherwise read as "no directory account", which is a different claim.

`<TeamComponent ShowAuditLogButton="true" />` adds a per-member audit action on the team page, pinned to
that member **and** that team, so a team owner/administrator can see what one of their members did inside
their own team. Hidden unless the caller holds `audit:read` — a system grant shows it on every team, a
team grant only on the selected one. The same exists per API key via `<ApiKeyView ShowAuditLogButton="true" />`
and `<SystemApiKeyView ShowAuditLogButton="true" />`, pinned to the key id.

Full scope matrix: [User management & directory](https://team.tharga.net/articles/user-management.html).

## Dependencies

- [Tharga.Blazor](https://www.nuget.org/packages/Tharga.Blazor) - Generic UI components.
- [Tharga.Team](https://www.nuget.org/packages/Tharga.Team) - Domain models and authorization primitives.
- [Tharga.Team.Service](https://www.nuget.org/packages/Tharga.Team.Service) - Audit types for AuditLogView.

## Related packages

| Package | Description |
|---------|-------------|
| [Tharga.Team.MongoDB](https://www.nuget.org/packages/Tharga.Team.MongoDB) | MongoDB persistence for teams and users |
| [Tharga.Team.Service](https://www.nuget.org/packages/Tharga.Team.Service) | Server-side API key auth, Swagger, audit logging |
