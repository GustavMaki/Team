using Microsoft.AspNetCore.Builder;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tharga.Team.Blazor.Features.Activity;
using Tharga.Team.WorkTime;
using Microsoft.Extensions.Options;
using Tharga.Blazor.Framework;
using Tharga.Team;
using Tharga.Team.Blazor.Features.Team;
using Tharga.Team.Service;
using Tharga.Team.Service.Audit;
using Tharga.Team.Service.Email;

namespace Tharga.Team.Blazor.Framework;

public static class ThargaBlazorRegistration
{
    /// <summary>
    /// Registers Tharga Team Blazor components on a host application builder, threading
    /// <see cref="IHostApplicationBuilder.Configuration"/> through automatically.
    /// </summary>
    public static void AddThargaTeamBlazor(this IHostApplicationBuilder builder, Action<ThargaBlazorOptions> options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddThargaTeamBlazor(options, builder.Configuration);
    }

    public static void AddThargaTeamBlazor(this IServiceCollection services, Action<ThargaBlazorOptions> options = null, IConfiguration configuration = null)
    {
        var o = new ThargaBlazorOptions();
        options?.Invoke(o);

        // Registration time, not startup: this is static configuration needing nothing from the container,
        // and the failure it prevents -- a selector with nothing in it -- is one a host would otherwise meet
        // as an empty dropdown in a dialog rather than as an error naming the setting.
        AccessLevelVisibility.Validate(o.HiddenAccessLevels);

        services.AddThargaBlazor(bo => bo.Title = o.Title, configuration);

        // The team components inject Blazored's ILocalStorageService. Tharga.Blazor registers it too but has deprecated that
        // and will drop it, so it is registered here, by the package that uses it. Registering twice is harmless.
        services.AddBlazoredLocalStorage();

        // UI string provider — a consumer-supplied provider (via AddTextProvider) localizes the strings;
        // otherwise the built-in default returns English.
        if (o._textProvider != null)
        {
            services.AddScoped(typeof(IThargaTextProvider), o._textProvider);
        }
        services.TryAddSingleton<IThargaTextProvider, DefaultThargaTextProvider>();

        // The same strings for text written outside a component -- mail and server-rendered pages -- so a host
        // translating the components translates those too. Scoped, because a host's provider may be.
        services.TryAddScoped<ITextResolver, ThargaTextResolver>();

        // Where the claims path keeps its lookups. TryAdd, so a host running more than one instance registers
        // a shared implementation and wins -- the built-in is process-local and cannot see another instance's
        // writes. Singleton because the services reading it are scoped: a scoped cache would live for one
        // request and cache nothing across the requests it exists to serve.
        services.TryAddSingleton<ITeamCache, InMemoryTeamCache>();

        // TryAdd, so the resolver AddThargaTeam registered from UserIdentityClaimTypes wins.
        services.TryAddSingleton(UserIdentityResolver.Default);

        // The composition root owns the cascade; each store registers its own ITeamPurgeParticipant. An
        // adapter package cannot register this - it depends on contracts, not on the domain.
        //
        // Scoped, not singleton: every participant reads a store, and those stores are scoped. It is only
        // ever resolved from the scoped authorization decorator, so there is nothing to gain from a longer
        // lifetime and a startup failure to lose.
        services.TryAddScoped<TeamPurgeCascade>();

        // The same shape for someone leaving a team: removal, leaving, and user deletion each run the
        // participants afterwards. Private API keys are the first; they are cleaned up through
        // IApiKeyAdministrationService, so this covers a host's own key store too (Tharga/Team#323).
        services.TryAddScoped<TeamMemberRemovalCascade>();

        // The one browser activity signal (Tharga/Team#399): per circuit, so it is the person on that circuit.
        services.TryAddScoped<ActivityTracker>();
        services.TryAddScoped<IActivitySignal>(sp => sp.GetRequiredService<ActivityTracker>());

        // The caller's own work time, opt-in through ThargaBlazorOptions.WorkTime. Registered always, like the stores; it reads nothing the host has not recorded.
        // A host with no IWorkTimeStore gets a clear failure on first use rather than a missing service at start-up.
        services.TryAddScoped<IWorkTimeService, WorkTimeService>();
        services.TryAddEnumerable(ServiceDescriptor.Transient<ITeamMemberRemovalParticipant, ApiKeyOwnerRemovalParticipant>());

        if (o._teamService != null)
        {
            services.AddScoped<ITeamStateService, TeamStateService>();
            services.TryAddScoped<ITeamEntryService, TeamEntryService>();

            // Scoped, like every other Blazor-side service here. It re-resolves the caller's real grant
            // per request rather than reading the (possibly reduced) principal, so it must not be a
            // singleton capturing anything.
            services.AddScoped<Features.Simulation.AccessSimulationState>();

            // Only when the host turned it on: without simulation there is nothing to record, and an
            // enricher that reads a cookie on every audit entry should not exist for a feature nobody
            // enabled.
            if (o.Simulation.Enabled)
            {
                services.AddSingleton<Tharga.Team.Service.Audit.IAuditEnricher, Features.Simulation.AccessSimulationAuditEnricher>();
            }

            services.AddScoped(o._teamService);
            services.AddScoped(typeof(ITeamService), sp => sp.GetRequiredService(o._teamService));

            // Built here, not by the container, so a host resolving its concrete service keys users the same way.
            var concreteUserService = o._userService;
            services.AddScoped(concreteUserService, sp =>
            {
                var instance = ActivatorUtilities.CreateInstance(sp, concreteUserService);
                if (instance is UserServiceBase identityKeyed)
                    identityKeyed.IdentityResolver = sp.GetRequiredService<UserIdentityResolver>();

                return instance;
            });
            services.AddScoped(typeof(IUserService), sp =>
            {
                var userService = sp.GetRequiredService(o._userService);

                // A first sign-in creates the user record while resolving the caller, outside any service the
                // auditing decorators wrap -- so it is subscribed per scope here rather than decorated.
                // Failing to audit must never fail the sign-in that triggered it (Tharga/Team#142).
                if (userService is UserServiceBase auditable)
                {
                    var auditLogger = sp.GetService<CompositeAuditLogger>();
                    var logger = sp.GetService<ILogger<UserServiceCompletenessCheck>>();

                    if (auditLogger != null)
                    {
                        var identityResolver = sp.GetRequiredService<UserIdentityResolver>();
                        auditable.UserCreatedEvent += (_, e) =>
                        {
                            try
                            {
                                auditLogger.Log(AuthAuditEntries.UserCreated(e.User, e.Principal, identityResolver));
                            }
                            catch (Exception ex)
                            {
                                logger?.LogWarning(ex, "Failed to audit the creation of a user on first sign-in.");
                            }
                        };
                        auditable.UserProfileRefreshedEvent += (_, e) =>
                        {
                            try
                            {
                                auditLogger.Log(AuthAuditEntries.UserProfileRefreshed(e.User, e.Name, e.EMail, e.Principal, identityResolver));
                            }
                            catch (Exception ex)
                            {
                                logger?.LogWarning(ex, "Failed to audit a profile refreshed from a sign-in.");
                            }
                        };
                    }
                }

                return userService;
            });

            // Runs at startup, once everything else is registered — reachability depends on whether an
            // icon store and a directory are present, and those may be registered after this point.
            var userServiceType = o._userService;
            var throwOnIncomplete = o.ThrowOnIncompleteUserService;
            services.AddSingleton<IHostedService>(sp => new UserServiceCompletenessCheck(
                sp, userServiceType, throwOnIncomplete,
                sp.GetService<ILogger<UserServiceCompletenessCheck>>()));

            if (o._memberType != null)
            {
                var managementServiceType = typeof(TeamManagementService<>).MakeGenericType(o._memberType);

                // Constructed explicitly rather than by container constructor selection. The gate needs the
                // principal accessor and the tenant-role service to see consent and custom roles, but both
                // are optional -- and the container picks the greediest constructor it can *fully* satisfy,
                // so one unregistered dependency would silently select a lesser overload and quietly go back
                // to refusing reads it should allow. GetService returns null for the absent ones instead.
                //
                // The cost of that choice is this argument list, which has to match the constructor exactly:
                // Activator does not fill in optional parameters, so a parameter added with a default -- a
                // source-compatible change everywhere else -- fails here at the first resolve, on every host,
                // with the build and the tests green (Tharga/Team#261, #265). ResolveEveryFacet in
                // TeamServiceResolutionTests is what catches it now.
                services.AddScoped(managementServiceType, sp => Activator.CreateInstance(
                    managementServiceType,
                    sp.GetRequiredService<ITeamService>(),
                    sp.GetService<IUserService>(),
                    sp.GetService<IScopeRegistry>(),
                    sp.GetService<ITeamPrincipalAccessor>(),
                    sp.GetService<ITenantRoleService>(),
                    sp.GetService<IOptions<ConsentOptions>>(),
                    sp.GetService<IOptions<InvitationOptions>>(),
                    sp.GetServices<ITeamAccessRequestObserver>(),
                    sp.GetService(typeof(ILogger<>).MakeGenericType(managementServiceType))));

                // TryAdd, so a host substituting or decorating one facet keeps its own. That is the one
                // legitimate reason this was ever left to the host, and it is answered here rather than
                // by making every host wire all five. Registering facets a host never resolves costs
                // nothing -- they are scoped and simply never constructed.
                foreach (var facet in TeamServiceFacets.All)
                    services.TryAddScoped(facet, sp => sp.GetRequiredService(managementServiceType));

                // After the facets exist, since it replaces one of them. Resolving an invite code is an
                // oracle by necessity -- the screen has to name the team -- so repeated failures from one
                // source are slowed and the first crossing is audited.
                services.AddInvitationThrottle();
            }

            // Reports at startup if any facet is still unresolvable, naming it. Without this the first
            // sign is a component failing to render -- which for a page nobody opens until production is
            // the worst place to find out.
            var teamServiceType = o._teamService;
            var throwOnIncompleteTeam = o.ThrowOnIncompleteTeamService;
            services.AddSingleton<IHostedService>(sp => new TeamServiceCompletenessCheck(
                sp, teamServiceType, throwOnIncompleteTeam,
                sp.GetService<ILogger<TeamServiceCompletenessCheck>>()));

            // A custom ITeamCache that the host's own services never received is the one way this seam can be
            // configured and silently not take effect -- and what it silently fails to do is keep authorization
            // fresh across instances. Registered unconditionally; it no-ops unless a custom cache is present.
            services.AddSingleton<IHostedService>(sp => new TeamCacheWiringCheck(
                sp, teamServiceType, userServiceType));

            // Stored icon settings, loaded at startup and re-read on an interval so an instance that did not
            // handle a change still picks it up. No-ops when no IIconSettingsStore is registered.
            services.AddHostedService<IconSettingsRefresher>();
            services.AddThargaIconSettings();

            if (o._apiKeyService != null)
            {
                services.AddAuditedApiKeyAdministrationService(o._apiKeyService);
            }

            // Register default team and API key scopes unless already registered
            if (!services.Any(d => d.ServiceType == typeof(IScopeRegistry)))
            {
                services.AddThargaScopes(scopes =>
                {
                    scopes.Register(TeamScopes.Read, AccessLevel.Viewer, "View team details and members.");
                    scopes.Register(TeamScopes.Manage, AccessLevel.Administrator, "Administer the team: rename, delete, and transfer ownership.");
                    scopes.Register(TeamScopes.MemberManage, AccessLevel.Administrator, "Manage team members — invite, remove, edit display names, and change access level, roles, and scope overrides.");
                    scopes.Register(ApiKeyScopes.Manage, AccessLevel.Administrator, "Create, refresh, lock, and delete API keys.");
                    scopes.Register(AuditScopes.Read, AccessLevel.Administrator, "View the audit log.");
                    // Administrator level, which yields "team owner or administrator" without naming
                    // them: those levels are granted every registered scope. A host can widen it to a
                    // tenant role, or withhold it, without a toolkit change.
                    scopes.Register(Features.Simulation.SimulationScopes.Simulate, AccessLevel.Administrator, "View the application as a less privileged user (de-escalation only).");
                });
            }

            // Warns when a code-registered role names a scope no one registered -- the shape a typo takes,
            // since role scopes are unvalidated strings. Warn rather than throw: naming an unregistered
            // scope on a role is the documented pre-3.14 way to get grant-only behaviour.
            services.AddSingleton<IHostedService>(sp => new UnregisteredRoleScopeCheck(
                sp.GetService<ITenantRoleRegistry>(),
                sp.GetService<IScopeRegistry>(),
                sp.GetService<ILogger<UnregisteredRoleScopeCheck>>()));

            // Built-in system scopes: teams:delete authorizes deleting any team (cross-team), users:manage
            // authorizes user administration. Merge-safe with any consumer ConfigureSystemScopes; grant
            // them via ConfigureSystemRoles or a system API key. SystemScopeRegistry.Register skips a name
            // already present, so these need no per-line guard -- the one that used to sit here was
            // forgotten once already (Tharga/Team#237).
            services.AddThargaSystemScopes(scopes =>
            {
                scopes.Register(SystemTeamScopes.Delete, "Delete any team (cross-team), regardless of membership or the AllowTeamCreation option.");
                scopes.Register(SystemTeamScopes.Purge, "Permanently remove a soft-deleted team and drop its storage. Irreversible, and the only team operation needing the database privilege to drop data.");
                scopes.Register(SystemUserScopes.Manage, "Administer users (cross-team): verify against the external directory, list directory-only users, and delete users.");
                scopes.Register(SystemTeamScopes.Manage, "Rename any team and set its icon (cross-team). Does not grant consent or custom-role changes.");
                scopes.Register(SystemApiKeyScopes.Oversee, "See and manage other members' private API keys in any team, to investigate an incident or retire a departed person's keys.");
                // The cross-team audit page and the MCP audit resource read every team's log through the oversight
                // service, which asks for this as a system scope. It was registered as a team scope only, so the page
                // said "Access denied" until a host registered it here itself; now a host only maps a role to it.
                scopes.Register(AuditScopes.Read, "Read the audit log of every team (cross-team), not only the selected team's.");
                // Demo mode. A system grant because the operation drops system scopes and application
                // roles -- inert for a caller holding none, which is every customer's own team owner. The
                // run-as half stays a team scope at Administrator (Tharga/Team#223).
                scopes.Register(Features.Simulation.SimulationScopes.Demo, "Drop your own system scopes and application roles, to see the application as an ordinary tenant user does.");
                scopes.Register(SystemTeamScopes.SetOwner, "Make any existing member the sole owner of any team, demoting every other owner. Covers a legacy team with several owners, a handover the sitting owner cannot perform, and a team with none.");
            });

            services.AddScoped<IUserManagementService>(sp => new UserManagementService(
                sp.GetRequiredService<IUserService>(),
                sp.GetRequiredService<ITeamService>(),
                sp.GetService<IUserDirectoryService>(),
                o.WriteNameToDirectory,
                sp.GetService<IUserIdentityDirectory>(),
                sp.GetService<IApiKeyAdministrationService>(),
                sp.GetService<IOptions<ApiKeyOptions>>()?.Value?.OwnerRemovedAction ?? PrivateKeyOwnerRemovedAction.Delete,
                sp.GetService<ILogger<UserManagementService>>()));

            // Server-side claims enrichment — always registered, reads selected_team_id cookie.
            // The membership/consent claim computation is shared with the in-circuit revalidator below.
            services.AddHttpContextAccessor();
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<TeamEntryCache>();
            services.TryAddSingleton<ITeamEntryGuardState>(sp => sp.GetRequiredService<TeamEntryCache>());
            services.TryAddSingleton<ITeamEntryNotifier>(sp => sp.GetRequiredService<TeamEntryCache>());
            services.TryAddScoped<TeamEntryEvaluator>();
            RegisterSessions(services, o.Sessions);
            services.TryAddScoped<TeamMembershipClaimsBuilder>();
            services.AddTransient<IClaimsTransformation, TeamServerClaimsTransformation>();

            // A caller's scope in a team other than the selected one, decided by the same builder (Tharga/Team#567).
            services.TryAddScoped<ITeamGrantService, TeamGrantService>();

            // Make scope/access-level proxies resolve the caller from the circuit too (not just HttpContext),
            // so [RequireScope]/[RequireAccessLevel] enforce in interactive Blazor Server as well as on the API.
            services.Replace(ServiceDescriptor.Scoped<ITeamPrincipalAccessor, BlazorTeamPrincipalAccessor>());

            // Audit entries written in a circuit name the person behind each activity, as the proxies above already resolve them (Tharga/Team#572).
            services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, AuditCallerCircuitHandler>());

            // Custom claims enricher — runs before member lookup and consent evaluation
            if (o._claimsEnricher != null)
            {
                services.AddScoped(typeof(ITeamClaimsEnricher), o._claimsEnricher);
            }

            if (!o.SkipAuthStateDecoration)
            {
                // Client-side (WASM) claims enrichment via JS interop / LocalStorage.
                // Only needed for pure WASM apps. Server/SSR apps use the transformation above.
                var existing = services.LastOrDefault(d => d.ServiceType == typeof(AuthenticationStateProvider));
                if (existing != null)
                {
                    services.Remove(existing);

                    if (existing.ImplementationType != null)
                    {
                        services.AddKeyedScoped(typeof(AuthenticationStateProvider), "inner-auth-state", existing.ImplementationType);
                    }
                    else if (existing.ImplementationFactory != null)
                    {
                        var factory = existing.ImplementationFactory;
                        services.AddKeyedScoped("inner-auth-state", (sp, _) => (AuthenticationStateProvider)factory(sp));
                    }
                }

                services.AddScoped<AuthenticationStateProvider, TeamClaimsAuthenticationStateProvider>();
            }

            // Periodic team-claim revalidation for live Blazor Server circuits (#127): re-evaluate
            // membership/access/consent on an interval and refresh the principal in place, so removals,
            // downgrades, and consent revocations stop being frozen for the life of the circuit. Server/SSR
            // only — SkipAuthStateDecoration (true for Server/SSR) is the existing hosting signal; a WASM
            // client has no server circuit to revalidate this way. The provider becomes the
            // ServerAuthenticationStateProvider (seeded via IHostEnvironmentAuthenticationStateProvider), so
            // both the UI and BlazorTeamPrincipalAccessor observe the refreshed claims. Only wrap the
            // framework's ServerAuthenticationStateProvider — never clobber a consumer- or test-supplied
            // provider (which would break its seeding).
            var existingAuthProvider = services.LastOrDefault(d => d.ServiceType == typeof(AuthenticationStateProvider));
            var wrapsServerProvider = existingAuthProvider?.ImplementationType != null
                && typeof(ServerAuthenticationStateProvider).IsAssignableFrom(existingAuthProvider.ImplementationType);
            if (o.ClaimRevalidation.Enabled && o.SkipAuthStateDecoration && wrapsServerProvider)
            {
                services.TryAddScoped<TeamClaimRevalidator>();
                services.AddScoped<TeamRevalidatingAuthenticationStateProvider>();
                services.Replace(ServiceDescriptor.Scoped<AuthenticationStateProvider>(
                    sp => sp.GetRequiredService<TeamRevalidatingAuthenticationStateProvider>()));
                services.Replace(ServiceDescriptor.Scoped<IHostEnvironmentAuthenticationStateProvider>(
                    sp => sp.GetRequiredService<TeamRevalidatingAuthenticationStateProvider>()));
            }
            else if (o.SkipAuthStateDecoration && wrapsServerProvider)
            {
                // Revalidation off: the framework's provider still has to issue a transported user's claims again (Tharga/Team#595).
                // Only the provider is replaced: the circuit reaches it by casting, as it reaches the framework's, so the interface
                // stays as the host registered it, or unregistered.
                services.AddScoped<TeamServerAuthenticationStateProvider>();
                services.Replace(ServiceDescriptor.Scoped<AuthenticationStateProvider>(
                    sp => sp.GetRequiredService<TeamServerAuthenticationStateProvider>()));
            }

            // A host hub reads its caller through this: a hub connection's user cannot be replaced once connected (Tharga/Team#595).
            services.TryAddScoped<ITeamHubUser, TeamHubUser>();
        }

        // Audit decorator for ITeamService — wrap when audit logging is configured. Uses deferred
        // resolution so AddThargaAuditLogging() can be called after AddThargaTeamBlazor().
        // (IApiKeyAdministrationService audit is owned by AddAuditedApiKeyAdministrationService, applied
        //  at resolve time, so it is order-independent and not clobbered by AddThargaApiKeyAuthentication.)
        if (o._teamService != null)
        {
            DecorateWithAudit<ITeamService>(services,
                (inner, logger, http) => new AuditingTeamServiceDecorator(inner, logger, http));

            // Service-layer authorization — outermost (checks before audit/operation), so the same scope
            // rules protect the Blazor circuit and any consumer's REST controller calling ITeamService.
            services.TryAddScoped<TeamAuthorizer>();
            DecorateWithAuthorization(services, new TeamLifecycleOptions { AllowTeamCreation = o.AllowTeamCreation });

            // User management gets the same treatment: audit inside, authorization outermost.
            DecorateWithAudit<IUserManagementService>(services,
                (inner, logger, http) => new AuditingUserManagementServiceDecorator(inner, logger, http));
            DecorateUserManagementWithAuthorization(services);

            // The user store itself: cross-user reads/writes require users:manage; self-service passes.
            DecorateUserServiceWithAuthorization(services);
        }

        RegisterIcons(services, o);
        services.AddSingleton(o.SignInMethods ?? new SignInMethodOptions());
        RegisterEmail(services, o);

        services.AddSingleton(Options.Create(o));
    }

    /// <summary>
    /// Server-side sessions (Tharga/Team#471): everything is registered, and nothing is active until the host registers an <see cref="ISessionPolicy"/>.
    /// </summary>
    /// <remarks>
    /// <b>The evaluator is built here rather than by the container</b>, because what it needs depends on what the host registered: with no policy it gets
    /// no session service and costs nothing, and with a policy but no store it still resolves, so the startup check, not a resolve error on some request,
    /// is what names the missing store.
    /// <para>
    /// <b>The check is chained into the cookie scheme with <c>PostConfigure</c></b>, so it wraps whatever handler the host or <c>AddThargaAuth</c>
    /// configured, in whichever order they were registered. A host's <c>EventsType</c> would silently replace it, which <see cref="SessionWiringCheck"/>
    /// refuses at startup.
    /// </para>
    /// <para>
    /// <b>The notifier is the session cache itself</b>, so an end announced anywhere, or relayed by the host, reaches the cache that must forget it. A host's
    /// own <see cref="IUserSessionNotifier"/> or <see cref="ITeamEntryNotifier"/> is refused at startup by <see cref="SessionNotifierWiringCheck"/>.
    /// </para>
    /// </remarks>
    private static void RegisterSessions(IServiceCollection services, SessionOptions sessions)
    {
        services.TryAddSingleton<SessionCache>();
        services.TryAddSingleton<IUserSessionNotifier>(sp => sp.GetRequiredService<SessionCache>());
        services.TryAddScoped<UserSessionService>();
        services.TryAddScoped<IUserSessionService>(sp => sp.GetRequiredService<UserSessionService>());
        services.TryAddScoped(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ThargaBlazorOptions>>();
            var policy = sp.GetService<ISessionPolicy>();
            var usable = policy != null && options.Value.Sessions?.Enabled == true && sp.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IUserSessionStore));

            return new SessionEvaluator(
                sp.GetRequiredService<SessionCache>(),
                options,
                sp.GetRequiredService<TimeProvider>(),
                policy,
                usable ? sp.GetRequiredService<UserSessionService>() : null,
                sp.GetService<ILogger<SessionEvaluator>>());
        });

        // The live watch (Tharga/Team#471), one per circuit; see the implementation guide, "Live sign-out".
        services.TryAddScoped<SessionCircuitScope>();
        services.TryAddScoped(sp => new SessionCircuit(
            sp.GetRequiredService<SessionCircuitScope>(),
            sp.GetService<AuthenticationStateProvider>(),
            sp.GetService<IHostEnvironmentAuthenticationStateProvider>(),
            sp.GetRequiredService<IUserSessionNotifier>(),
            sp.GetRequiredService<IOptions<ThargaBlazorOptions>>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<SessionCircuit>>()));
        services.TryAddScoped<ISessionCircuit>(sp => sp.GetRequiredService<SessionCircuit>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, SessionCircuitHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SessionNotifierWiringCheck>());

        services.PostConfigure<CookieAuthenticationOptions>(sessions?.CookieScheme ?? CookieAuthenticationDefaults.AuthenticationScheme, cookie =>
        {
            cookie.Events ??= new CookieAuthenticationEvents();
            cookie.Events.OnValidatePrincipal = SessionCookieEvents.Chain(cookie.Events.OnValidatePrincipal);
            cookie.Events.OnRedirectToLogin = SessionCookieEvents.ChainRedirectToLogin(cookie.Events.OnRedirectToLogin);
        });

        services.AddSingleton<IHostedService>(sp => new SessionWiringCheck(
            sp.GetRequiredService<IServiceProviderIsService>(),
            sp.GetRequiredService<IOptions<ThargaBlazorOptions>>(),
            sp.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()));
    }

    /// <summary>
    /// Icons — two seams with built-in defaults. Storage: a custom <see cref="IIconStore"/> wins over the
    /// built-in <c>MongoIconStore</c> (registered by <c>AddThargaTeamRepository</c>). Sourcing:
    /// <see cref="StoredIconSource"/> is registered FIRST so a stored icon takes precedence, then consumer
    /// sources fill in, then the fallbacks.
    /// </summary>
    /// <remarks>
    /// Registered here rather than in the <c>AddThargaTeam</c> facade, and unconditionally. <c>LoginDisplay</c>
    /// sits in the layout and hard-injects <see cref="Features.User.AvatarChangeNotifier"/>, so a host on the
    /// documented granular path used to get <c>InvalidOperationException</c> on every render, taking the
    /// circuit with it (Tharga/Team#157). An opt-in would have reproduced the same crash for anyone who
    /// forgot it, and <c>ValidateOnBuild</c> cannot warn them — Blazor resolves <c>@inject</c> properties at
    /// render time, outside the graph the validator walks.
    /// </remarks>
    private static void RegisterIcons(IServiceCollection services, ThargaBlazorOptions o)
    {
        // Every property, not a named list. Copying only MaxBytes and AllowedContentTypes meant
        // o.Icon.MaxUploadBytes and o.Icon.MaxDimension compiled, read naturally and did nothing
        // (Tharga/Team#177) -- and MaxUploadBytes is the one a consumer most often needs to raise, because with
        // an image processor registered it is the only thing standing between a phone photo and a successful
        // upload.
        services.Configure<IconOptions>(io => OptionsForwarder.Copy(o.Icon, io));

        if (o._iconStoreType != null)
        {
            services.AddScoped(typeof(IIconStore), o._iconStoreType);
        }

        services.AddSingleton(o.IconSettings);
        services.AddScoped<IIconSource, StoredIconSource>();
        foreach (var sourceType in o._iconSourceTypes)
        {
            services.AddScoped(typeof(IIconSource), sourceType);
        }

        // Fallbacks for users with no uploaded/custom icon (an upload thus overrides them): Gravatar (if
        // enabled), then a configured generic default image, then the avatar's own initials.
        services.AddScoped<IIconSource, GravatarIconSource>();
        services.AddScoped<IIconSource, DefaultIconSource>();
        services.AddScoped<IIconResolver, IconResolver>();

        // The processor is optional in principle -- absent means "store icons as-is" -- but the two upload
        // dialogs live in this package and inject it as required, so absent meant a dead dialog and a
        // terminated circuit rather than a stored-as-is icon (Tharga/Team#266). The no-op default was
        // registered by Tharga.Team.MongoDB, which is the wrong package to own it: it is not the one whose
        // components need it, and a host is not obliged to use it. TryAdd, so AddThargaImageProcessing's
        // real implementation still wins whichever order the two are called in.
        services.TryAddScoped<IIconProcessor, NoOpIconProcessor>();

        services.AddScoped<Features.User.AvatarChangeNotifier>();
        services.AddHttpClient(IconHttpClientName);
    }

    /// <summary>
    /// The email sender: a custom implementation, or the SMTP settings that <c>Tharga.Team.Email</c>'s
    /// <c>AddThargaEmailInvitations</c> sends with — with a startup warning when settings exist and no sender does.
    /// </summary>
    /// <remarks>
    /// Registered here rather than only in the <c>AddThargaTeam</c> facade (Tharga/Team#176). It used to
    /// exist only there, so a granular host had to reproduce it by hand against internal knowledge of what
    /// the facade does — and it failed more quietly than the icon equivalent (#157), because
    /// <c>InviteUserDialog</c> and <c>TeamComponent</c> both resolve the sender with <c>GetService</c> and
    /// degrade to manual link copying. A granular host got no error; invitations simply were never sent, and
    /// the fallback looked like intended behaviour.
    /// <para>
    /// Nothing is registered when neither is configured, so <c>GetService&lt;ITeamEmailSender&gt;()</c>
    /// returning null keeps meaning "no email configured" rather than "wiring forgotten".
    /// </para>
    /// </remarks>
    private static void RegisterEmail(IServiceCollection services, ThargaBlazorOptions o)
    {
        if (o._emailSenderType != null)
        {
            // Registered for a custom sender too, so it can inject IOutboundMailPolicy and apply the same rules.
            services.AddOutboundMailPolicy();
            services.AddScoped(typeof(ITeamEmailSender), o._emailSenderType);
            return;
        }

        if (o.Email == null) return;

        services.AddOutboundMailPolicy();

        // Copied whole rather than property-by-property: a named list is what dropped two IconOptions
        // properties on this same path (Tharga/Team#177). FromName is assigned after the copy because it
        // alone has a fallback -- the application title, so an unconfigured sender name is still meaningful.
        var fromName = o.Email.FromName ?? o.Title;
        services.Configure<EmailOptions>(eo =>
        {
            OptionsForwarder.Copy(o.Email, eo);
            eo.FromName = fromName;
        });

        // The SMTP sender itself lives in Tharga.Team.Email (AddThargaEmailInvitations), so MailKit reaches only
        // hosts that send mail; this package can only say when it is missing.
        services.AddSingleton<IHostedService, InvitationSenderCheck>();
    }

    /// <summary>Named client used to fetch remote icon images (e.g. Gravatar).</summary>
    internal const string IconHttpClientName = "tharga-icon-download";

    /// <summary>
    /// Maps the middleware and endpoints the Blazor layer needs — the icon-serving endpoint at
    /// <see cref="IconRoute.Base"/>/{reference}, and the endpoint the page reports session activity to
    /// (<c>POST /_tharga/session/activity</c>). Call this once on the built application when using the
    /// granular setup path; <c>UseThargaTeam</c> calls it for you.
    /// </summary>
    /// <remarks>
    /// The counterpart to <see cref="AddThargaTeamBlazor(IHostApplicationBuilder, Action{ThargaBlazorOptions})"/>,
    /// mirroring the existing <c>AddThargaAuth</c> / <c>UseThargaAuth</c> pair. Without it a granular host
    /// could register the icon chain and still not serve a stored icon back, because the endpoint was
    /// mapped only by the facade (Tharga/Team#157).
    /// </remarks>
    public static void UseThargaTeamBlazor(this WebApplication app)
    {
        app.MapGet($"{IconRoute.Base}/{{reference}}", async (string reference, HttpContext context, CancellationToken cancellationToken) =>
        {
            if (context.User?.Identity?.IsAuthenticated != true)
                return Results.Unauthorized();

            var store = context.RequestServices.GetService<IIconStore>();
            if (store == null)
                return Results.NotFound();

            var content = await store.LoadAsync(reference, cancellationToken);
            if (content == null)
                return Results.NotFound();

            context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.File(content.Data, content.ContentType);
        });

        // Where the page reports that someone is using it, so an idle timeout counts what they do inside a circuit (Tharga/Team#471).
        // Mapped for every host; with no session policy it answers and does nothing.
        SessionActivityEndpoint.Map(app);
    }

    private static void DecorateWithAuthorization(IServiceCollection services, TeamLifecycleOptions lifecycle)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(ITeamService));
        if (existing == null) return;

        services.Remove(existing);

        services.AddScoped<ITeamService>(sp =>
        {
            ITeamService inner;
            if (existing.ImplementationFactory != null)
                inner = (ITeamService)existing.ImplementationFactory(sp);
            else if (existing.ImplementationType != null)
                inner = (ITeamService)ActivatorUtilities.CreateInstance(sp, existing.ImplementationType);
            else
                throw new InvalidOperationException("Cannot resolve inner ITeamService for authorization decoration.");

            var authorizer = sp.GetRequiredService<TeamAuthorizer>();
            var scopeRegistry = sp.GetService<IScopeRegistry>();
            var tenantRoleRegistry = sp.GetService<ITenantRoleRegistry>();
            var dynamicRoleOptions = sp.GetService<DynamicTenantRoleOptions>();
            var purgeCascade = sp.GetService<TeamPurgeCascade>();
            var consentOptions = sp.GetService<IOptions<ConsentOptions>>()?.Value;
            var memberRemovalCascade = sp.GetService<TeamMemberRemovalCascade>();
            // Over the inner service, not resolved from the container: the default ITenantRoleService is built on
            // ITeamService, which this factory is producing. Custom roles are read, never changed, so the
            // authorization layer has nothing to add.
            var tenantRoleService = new TenantRoleService(inner, scopeRegistry, tenantRoleRegistry);
            return new AuthorizationTeamServiceDecorator(inner, authorizer, lifecycle, scopeRegistry, tenantRoleRegistry, dynamicRoleOptions?.ManageScope, purgeCascade, consentOptions, memberRemovalCascade, tenantRoleService);
        });
    }

    private static void DecorateUserServiceWithAuthorization(IServiceCollection services)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(IUserService));
        if (existing == null) return;

        services.Remove(existing);

        services.AddKeyedScoped<IUserService>(UserServiceKeys.Inner, (sp, _) =>
        {
            IUserService inner;
            if (existing.ImplementationFactory != null)
                inner = (IUserService)existing.ImplementationFactory(sp);
            else if (existing.ImplementationType != null)
                inner = (IUserService)ActivatorUtilities.CreateInstance(sp, existing.ImplementationType);
            else
                throw new InvalidOperationException("Cannot resolve inner IUserService for authorization decoration.");

            // Cache invalidation sits closest to the store, so it runs on the write that actually
            // happened — after authorization has already decided the call may proceed.
            return new CacheInvalidatingUserServiceDecorator(inner);
        });

        services.AddScoped<IUserService>(sp =>
            new AuthorizationUserServiceDecorator(sp.GetRequiredKeyedService<IUserService>(UserServiceKeys.Inner), sp.GetRequiredService<TeamAuthorizer>(), sp.GetRequiredService<ITeamService>));
    }

    private static void DecorateUserManagementWithAuthorization(IServiceCollection services)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(IUserManagementService));
        if (existing == null) return;

        services.Remove(existing);

        services.AddScoped<IUserManagementService>(sp =>
        {
            IUserManagementService inner;
            if (existing.ImplementationFactory != null)
                inner = (IUserManagementService)existing.ImplementationFactory(sp);
            else if (existing.ImplementationType != null)
                inner = (IUserManagementService)ActivatorUtilities.CreateInstance(sp, existing.ImplementationType);
            else
                throw new InvalidOperationException("Cannot resolve inner IUserManagementService for authorization decoration.");

            return new AuthorizationUserManagementServiceDecorator(inner, sp.GetRequiredService<TeamAuthorizer>());
        });
    }

    private static void DecorateWithAudit<TService>(
        IServiceCollection services,
        Func<TService, CompositeAuditLogger, IHttpContextAccessor, TService> factory)
        where TService : class
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(TService));
        if (existing == null) return;

        services.Remove(existing);

        services.AddScoped(sp =>
        {
            // Resolve the inner service from the original registration
            TService inner;
            if (existing.ImplementationFactory != null)
                inner = (TService)existing.ImplementationFactory(sp);
            else if (existing.ImplementationType != null)
                inner = (TService)ActivatorUtilities.CreateInstance(sp, existing.ImplementationType);
            else
                throw new InvalidOperationException($"Cannot resolve inner {typeof(TService).Name} — no factory or type.");

            var auditLogger = sp.GetService<CompositeAuditLogger>();
            if (auditLogger == null) return inner;

            var httpContextAccessor = sp.GetRequiredService<IHttpContextAccessor>();
            return factory(inner, auditLogger, httpContextAccessor);
        });
    }
}
