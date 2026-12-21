using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ObjeX.Core.Interfaces;
using ObjeX.Core.Models;
using ObjeX.Infrastructure.Data;

namespace ObjeX.Tests.Integration;

public class StorageQuotaServiceTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private async Task<string> CreateUserAsync(string username, string role, long? quota, params long[] bucketSizes)
    {
        using var scope = factory.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();

        var user = new User { UserName = username, Email = $"{username}@test.local", EmailConfirmed = true, StorageQuotaBytes = quota };
        Assert.True((await userManager.CreateAsync(user, "test1234")).Succeeded);
        await userManager.AddToRoleAsync(user, role);

        var i = 0;
        foreach (var size in bucketSizes)
            db.Buckets.Add(new Bucket { Name = $"{username}-b{i++}", OwnerId = user.Id, TotalSize = size });

        var settings = await db.SystemSettings.FindAsync(1) ?? db.SystemSettings.Add(new SystemSettings { Id = 1 }).Entity;
        settings.DefaultStorageQuotaBytes = 1000;
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<StorageQuotaStatus> GetAsync(string userId)
    {
        using var scope = factory.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IStorageQuotaService>().GetAsync(userId);
    }

    [Fact]
    public async Task UserRole_WithoutOwnQuota_GetsGlobalDefault_AndSumOfOwnedBuckets()
    {
        var id = await CreateUserAsync("quota-user-default", "User", null, 300, 200);

        var status = await GetAsync(id);

        Assert.Equal(500, status.UsedBytes);
        Assert.Equal(1000, status.QuotaBytes);
        Assert.Equal(50, status.UsedPercent);
    }

    [Fact]
    public async Task OwnQuota_WinsOverGlobalDefault_ForAnyRole()
    {
        var user = await CreateUserAsync("quota-user-own", "User", 50);
        var manager = await CreateUserAsync("quota-manager-own", "Manager", 70);

        Assert.Equal(50, (await GetAsync(user)).QuotaBytes);
        Assert.Equal(70, (await GetAsync(manager)).QuotaBytes);
    }

    private async Task<QuotaExceeded?> CheckWriteAsync(string bucket, string key, long newSize)
    {
        using var scope = factory.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IStorageQuotaService>().CheckWriteAsync(bucket, key, newSize);
    }

    private async Task AddObjectAsync(string bucket, string key, long size)
    {
        using var scope = factory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();
        db.BlobObjects.Add(new BlobObject { BucketName = bucket, Key = key, Size = size, ETag = "e" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CheckWrite_NewKey_ChargesTheFullSizeToTheBucketOwner()
    {
        await CreateUserAsync("check-new", "User", 1000, 600);

        Assert.Null(await CheckWriteAsync("check-new-b0", "fits.bin", 400));
        Assert.Equal(new QuotaExceeded(1001, 1000), await CheckWriteAsync("check-new-b0", "too-big.bin", 401));
    }

    [Fact]
    public async Task CheckWrite_Overwrite_ChargesOnlyTheGrowth()
    {
        await CreateUserAsync("check-overwrite", "User", 1000, 900);
        await AddObjectAsync("check-overwrite-b0", "same.bin", 300);

        Assert.Null(await CheckWriteAsync("check-overwrite-b0", "same.bin", 400));
        Assert.Null(await CheckWriteAsync("check-overwrite-b0", "same.bin", 10));
        Assert.Equal(new QuotaExceeded(1001, 1000), await CheckWriteAsync("check-overwrite-b0", "same.bin", 401));
    }

    [Fact]
    public async Task CheckWrite_UnlimitedOwnerOrUnknownBucket_PassesAnySize()
    {
        await CreateUserAsync("check-unlimited", "Manager", null, 900);

        Assert.Null(await CheckWriteAsync("check-unlimited-b0", "huge.bin", long.MaxValue / 2));
        Assert.Null(await CheckWriteAsync("no-such-bucket", "huge.bin", long.MaxValue / 2));
    }

    private IStorageQuotaService Quota => factory.Services.GetRequiredService<IStorageQuotaService>();

    // Through the metadata service, so the bucket's TotalSize grows like after a real upload.
    private async Task SaveObjectAsync(string bucket, string key, long size)
    {
        using var scope = factory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMetadataService>()
            .SaveObjectAsync(new BlobObject { BucketName = bucket, Key = key, Size = size, ETag = "e" });
    }

    [Fact]
    public async Task WriteWithinQuota_SecondWriteWaitsForTheFirst_AndCountsIt()
    {
        await CreateUserAsync("write-gate", "User", 1000, 0);
        var firstInside = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var secondWrote = false;

        var first = Quota.WriteWithinQuotaAsync("write-gate-b0", "first.bin", 600, async () =>
        {
            firstInside.SetResult();
            await releaseFirst.Task;
            await SaveObjectAsync("write-gate-b0", "first.bin", 600);
        }, TestContext.Current.CancellationToken);
        await firstInside.Task;
        var second = Quota.WriteWithinQuotaAsync("write-gate-b0", "second.bin", 600, () =>
        {
            secondWrote = true;
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);

        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);

        releaseFirst.SetResult();
        Assert.Null(await first);
        Assert.Equal(new QuotaExceeded(1200, 1000), await second);
        Assert.False(secondWrote);
    }

    [Fact]
    public async Task WriteWithinQuota_UnlimitedOwner_WritesInParallel()
    {
        await CreateUserAsync("write-unlimited", "Manager", null, 0);
        var releaseFirst = new TaskCompletionSource();

        var first = Quota.WriteWithinQuotaAsync("write-unlimited-b0", "first.bin", 600, () => releaseFirst.Task, TestContext.Current.CancellationToken);
        var second = Quota.WriteWithinQuotaAsync("write-unlimited-b0", "second.bin", 600, () => Task.CompletedTask, TestContext.Current.CancellationToken);

        Assert.Null(await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        releaseFirst.SetResult();
        Assert.Null(await first);
    }

    // Two uploads of one key would otherwise move their files and write their rows in any order: bytes of one, row of the other.
    [Fact]
    public async Task WriteWithinQuota_SameKey_WritesOneAtATime_EvenWithoutQuota()
    {
        await CreateUserAsync("write-same-key", "Manager", null, 0);
        var firstInside = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var secondWrote = false;

        var first = Quota.WriteWithinQuotaAsync("write-same-key-b0", "same.bin", 600, async () =>
        {
            firstInside.SetResult();
            await releaseFirst.Task;
        }, TestContext.Current.CancellationToken);
        await firstInside.Task;
        var second = Quota.WriteWithinQuotaAsync("write-same-key-b0", "same.bin", 600, () =>
        {
            secondWrote = true;
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);

        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(secondWrote);

        releaseFirst.SetResult();
        Assert.Null(await first);
        Assert.Null(await second);
        Assert.True(secondWrote);
    }

    [Fact]
    public async Task WriteWithinQuota_Refused_LeavesTheWriteUndone()
    {
        await CreateUserAsync("write-refused", "User", 1000, 900);
        var wrote = false;

        var exceeded = await Quota.WriteWithinQuotaAsync("write-refused-b0", "big.bin", 101, () =>
        {
            wrote = true;
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);

        Assert.Equal(new QuotaExceeded(1001, 1000), exceeded);
        Assert.False(wrote);
    }

    [Fact]
    public async Task PrivilegedRole_WithoutOwnQuota_IsUnlimited()
    {
        var id = await CreateUserAsync("quota-manager-unlimited", "Manager", null, 900);

        var status = await GetAsync(id);

        Assert.Equal(900, status.UsedBytes);
        Assert.Null(status.QuotaBytes);
        Assert.False(status.HasQuota);
    }
}
