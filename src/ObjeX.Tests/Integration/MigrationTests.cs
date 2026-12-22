using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ObjeX.Infrastructure.Data;

namespace ObjeX.Tests.Integration;

/// <summary>A model change without its migration stops the production start; CI runs this once per provider.</summary>
public class MigrationTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    [Fact]
    public void TheModel_HasNoChangesWithoutAMigration()
    {
        using var scope = factory.CreateScope();
        Assert.False(scope.ServiceProvider.GetRequiredService<ObjeXDbContext>().Database.HasPendingModelChanges());
    }
}
