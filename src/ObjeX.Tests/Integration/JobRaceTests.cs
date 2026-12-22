using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ObjeX.Core.Interfaces;
using ObjeX.Core.Models;
using ObjeX.Infrastructure.Jobs;
using ObjeX.Infrastructure.Storage;

namespace ObjeX.Tests.Integration;

/// <summary>The weekly jobs run beside live uploads: they must not take an upload's parts or call an overwrite corrupt.</summary>
public class JobRaceTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    [Fact]
    public async Task MultipartSweep_KeepsAFreshPartsFolderWithoutRow()
    {
        var dir = Path.Combine(factory.BlobBasePath, "_multipart", Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "1.part"), "x", TestContext.Current.CancellationToken);

        using var scope = factory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CleanupAbandonedMultipartJob>().ExecuteAsync();
        Assert.True(Directory.Exists(dir), "an upload initiated during the run has a folder before the job sees its row");

        Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow.AddDays(-2));
        await scope.ServiceProvider.GetRequiredService<CleanupAbandonedMultipartJob>().ExecuteAsync();
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public async Task IntegrityJob_ObjectOverwrittenDuringTheRun_IsNotCorrupt()
    {
        using var scope = factory.CreateScope();
        var sp = scope.ServiceProvider;
        var metadata = sp.GetRequiredService<IMetadataService>();
        await sp.GetRequiredService<IObjectStorageService>().StoreAsync("test-bucket", "race/overwritten.txt", new MemoryStream("new"u8.ToArray()), TestContext.Current.CancellationToken);
        await metadata.SaveObjectAsync(new BlobObject { BucketName = "test-bucket", Key = "race/overwritten.txt", ETag = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData("new"u8)), Size = 3 }, ctk: TestContext.Current.CancellationToken);

        // The job's snapshot still holds the ETag from before the overwrite.
        var stale = StaleSnapshot.Wrap(metadata, o => o.Key == "race/overwritten.txt" ? new BlobObject { BucketName = o.BucketName, Key = o.Key, ETag = "0123456789abcdef0123456789abcdef", Size = 3 } : o);
        var result = await new VerifyBlobIntegrityJob(stale, sp.GetRequiredService<FileSystemStorageService>(), NullLogger<VerifyBlobIntegrityJob>.Instance).ExecuteAsync();

        Assert.Equal(0, result.Corrupted);
    }

    /// <summary>Passes every call through, except that ListAllObjectsAsync returns objects as they were earlier.</summary>
    public class StaleSnapshot : DispatchProxy
    {
        private IMetadataService _inner = null!;
        private Func<BlobObject, BlobObject> _then = null!;

        public static IMetadataService Wrap(IMetadataService inner, Func<BlobObject, BlobObject> then)
        {
            var proxy = Create<IMetadataService, StaleSnapshot>();
            ((StaleSnapshot)(object)proxy)._inner = inner;
            ((StaleSnapshot)(object)proxy)._then = then;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == nameof(IMetadataService.ListAllObjectsAsync)
                ? Snapshot((CancellationToken)args![0]!)
                : method.Invoke(_inner, args);

        private async Task<IEnumerable<BlobObject>> Snapshot(CancellationToken ctk) => (await _inner.ListAllObjectsAsync(ctk)).Select(_then).ToList();
    }
}
