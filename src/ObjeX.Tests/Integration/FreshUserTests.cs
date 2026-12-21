using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ObjeX.Core.Models;
using ObjeX.Infrastructure.Data;
using ObjeX.Web.Helpers;

namespace ObjeX.Tests.Integration;

/// <summary>The Users page keeps one UserManager for the circuit; a user changed elsewhere must not make its updates fail.</summary>
public class FreshUserTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    [Fact]
    public async Task UpdateAfterAChangeElsewhere_Succeeds()
    {
        using var circuit = factory.CreateScope();
        var users = circuit.ServiceProvider.GetRequiredService<UserManager<User>>();
        var created = new User { UserName = "fresh-user", Email = "fresh-user@test.local" };
        Assert.True((await users.CreateAsync(created, "test1234")).Succeeded);

        using (var elsewhere = factory.CreateScope())
        {
            var other = elsewhere.ServiceProvider.GetRequiredService<UserManager<User>>();
            await other.UpdateSecurityStampAsync((await other.FindByIdAsync(created.Id))!);
        }

        var user = (await users.FindFreshAsync(circuit.ServiceProvider.GetRequiredService<ObjeXDbContext>(), created.Id))!;
        user.IsDeactivated = true;

        Assert.True((await users.UpdateAsync(user)).Succeeded);
    }
}
