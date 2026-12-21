using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ObjeX.Infrastructure.Data;

namespace ObjeX.Tests.Integration;

/// <summary>PostgreSQL allows 100 connections; a finished factory must not keep its idle pool while the next classes run.</summary>
public class FactoryCleanupTests
{
    [Fact]
    public async Task DisposedFactory_LeavesNoConnectionToItsDatabase()
    {
        var server = Environment.GetEnvironmentVariable(ObjeXFactory.PostgresVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(server), "PostgreSQL only");

        string database;
        await using (var factory = new ObjeXFactory())
        {
            using var scope = factory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();
            database = db.Database.GetDbConnection().Database;
            await db.Buckets.CountAsync(TestContext.Current.CancellationToken);
        }

        await using var admin = new NpgsqlConnection(server);
        await admin.OpenAsync(TestContext.Current.CancellationToken);
        await using var count = new NpgsqlCommand("select count(*) from pg_stat_activity where datname = @db", admin);
        count.Parameters.AddWithValue("db", database);
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!);
    }
}
