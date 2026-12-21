using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ObjeX.Api.Auth;
using ObjeX.Core.Models;

namespace ObjeX.Tests.Integration;

public class RevalidationTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    [Theory]
    [InlineData("none")]
    [InlineData("deactivate")]
    [InlineData("stamp")]
    [InlineData("delete")]
    public async Task Circuit_EndsOnceTheAccountChanges(string change)
    {
        using var scope = factory.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var stampClaim = scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>().Value.ClaimsIdentity.SecurityStampClaimType;
        var user = new User { UserName = $"reval-{change}", Email = $"reval-{change}@test.local" };
        Assert.True((await users.CreateAsync(user, "test1234")).Succeeded);
        var principal = await scope.ServiceProvider.GetRequiredService<SignInManager<User>>().CreateUserPrincipalAsync(user);

        switch (change)
        {
            case "deactivate": user.IsDeactivated = true; await users.UpdateAsync(user); break;
            case "stamp": await users.UpdateSecurityStampAsync(user); break;
            case "delete": await users.DeleteAsync(user); break;
        }

        Assert.Equal(change == "none", await RevalidatingIdentityStateProvider.IsCurrentAsync(users, principal, stampClaim));
    }
}
