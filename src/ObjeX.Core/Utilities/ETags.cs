using System.Security.Cryptography;
using ObjeX.Core.Interfaces;

namespace ObjeX.Core.Utilities;

/// <summary>Tells a multipart ETag apart from a plain one: multipart is MD5 of the concatenated part MD5s plus "-N", so re-hashing the assembled blob never reproduces it.</summary>
public static class ETags
{
    public static bool IsMultipart(string? etag) =>
        etag is not null && etag.Contains('-');

    /// <summary>The plain ETag of the stored blob, hashed from the stream without buffering it.</summary>
    public static async Task<string> ComputeAsync(IObjectStorageService storage, string bucket, string key, CancellationToken ctk)
    {
        await using var blob = await storage.RetrieveAsync(bucket, key, ctk);
        return Convert.ToHexStringLower(await MD5.HashDataAsync(blob, ctk));
    }
}
