using Microsoft.Extensions.Logging.Abstractions;

using ObjeX.Infrastructure.Hashing;
using ObjeX.Infrastructure.Storage;

namespace ObjeX.Tests.Unit;

public class FileSystemStorageServiceTests : IDisposable
{
    private const string Bucket = "staging-bucket";
    private const string Key = "staged/object.bin";

    private readonly string _basePath = Path.Combine(Path.GetTempPath(), $"objex-staging-{Guid.NewGuid():N}");
    private readonly FileSystemStorageService _storage;

    public FileSystemStorageServiceTests() =>
        _storage = new FileSystemStorageService(_basePath, new Sha256HashService(), NullLogger<FileSystemStorageService>.Instance);

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        if (Directory.Exists(_basePath))
            Directory.Delete(_basePath, recursive: true);
    }

    private int Count(string pattern) =>
        Directory.EnumerateFiles(_basePath, pattern, SearchOption.AllDirectories).Count();

    [Fact]
    public async Task Stage_WithoutCommit_LeavesNothingBehind()
    {
        await using (await _storage.StageAsync(Bucket, Key, new MemoryStream("staged bytes"u8.ToArray()), TestContext.Current.CancellationToken))
        {
            Assert.Equal(1, Count("*.tmp"));
            Assert.Equal(0, Count("*.blob"));
        }

        Assert.Equal(0, Count("*.tmp"));
        Assert.Equal(0, Count("*.blob"));
        Assert.False(await _storage.ExistsAsync(Bucket, Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Stage_ThenCommit_WritesTheBlob()
    {
        var content = "committed bytes"u8.ToArray();

        await using var staged = await _storage.StageAsync(Bucket, Key, new MemoryStream(content), TestContext.Current.CancellationToken);
        Assert.Equal(content.Length, staged.Size);

        var path = await staged.CommitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, Count("*.tmp"));
        Assert.Equal(1, Count("*.blob"));
        Assert.True(await _storage.ExistsAsync(Bucket, Key, TestContext.Current.CancellationToken));
        Assert.Equal(content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("protected..txt", "protectedtxt")]
    [InlineData("a..b/c", "ab/c")]
    [InlineData("dir\\file", "dir/file")]
    public async Task DistinctKeys_NeverShareABlob(string keyA, string keyB)
    {
        await _storage.StoreAsync(Bucket, keyB, new MemoryStream("victim"u8.ToArray()), TestContext.Current.CancellationToken);
        await _storage.StoreAsync(Bucket, keyA, new MemoryStream("attacker"u8.ToArray()), TestContext.Current.CancellationToken);

        await using var victim = await _storage.RetrieveAsync(Bucket, keyB, TestContext.Current.CancellationToken);
        using var reader = new StreamReader(victim);
        Assert.Equal("victim", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, Count("*.blob"));
    }
}
