using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using ObjeX.Core.Models;

namespace ObjeX.Api.Auth;

/// <summary>Ends an open circuit within a minute once the account is deleted, deactivated or its security stamp changes (role, password).</summary>
public sealed class RevalidatingIdentityStateProvider(ILoggerFactory loggerFactory, IServiceScopeFactory scopes, IOptions<IdentityOptions> identity)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override TimeSpan RevalidationInterval => Interval;

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken ctk)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await IsCurrentAsync(scope.ServiceProvider.GetRequiredService<UserManager<User>>(), state.User, identity.Value.ClaimsIdentity.SecurityStampClaimType);
    }

    public static async Task<bool> IsCurrentAsync(UserManager<User> users, ClaimsPrincipal principal, string stampClaimType) =>
        await users.GetUserAsync(principal) is { IsDeactivated: false } user
        && principal.FindFirstValue(stampClaimType) == await users.GetSecurityStampAsync(user);
}
