using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.Extensions.DependencyInjection;

namespace Tharga.Team.Blazor.Framework;

/// <summary>
/// The framework's server authentication state provider, with the claims of a transported user issued again as a circuit
/// receives it (Tharga/Team#595). Registered for Blazor Server when claim revalidation is turned off.
/// </summary>
/// <remarks>
/// <see cref="TeamRevalidatingAuthenticationStateProvider"/> does the same when revalidation is on, so a host using
/// <see cref="TeamClaims.ForTransport"/> gets a rebuilt user whichever it chose.
/// </remarks>
internal sealed class TeamServerAuthenticationStateProvider(IServiceScopeFactory scopeFactory) : ServerAuthenticationStateProvider, IHostEnvironmentAuthenticationStateProvider
{
    void IHostEnvironmentAuthenticationStateProvider.SetAuthenticationState(Task<AuthenticationState> authenticationStateTask)
        => SetAuthenticationState(TransportedClaims.WhenRebuilt(authenticationStateTask, scopeFactory));
}
