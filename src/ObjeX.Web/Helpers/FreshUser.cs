using Microsoft.AspNetCore.Identity;
using ObjeX.Core.Models;
using ObjeX.Infrastructure.Data;

namespace ObjeX.Web.Helpers;

public static class FreshUser
{
    /// <summary>FindByIdAsync, reloaded: Identity's context lives as long as the circuit and keeps a user tracked with
    /// the concurrency stamp of its first read, so a change made elsewhere would fail every later update.</summary>
    public static async Task<User?> FindFreshAsync(this UserManager<User> users, ObjeXDbContext identityContext, string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is not null)
            await identityContext.Entry(user).ReloadAsync();
        return user;
    }
}
