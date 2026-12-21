using System.Security.Cryptography;

namespace ObjeX.Core.Utilities;

/// <summary>Tells a multipart ETag apart from a plain one: multipart is MD5 of the concatenated part MD5s plus "-N", so re-hashing the assembled blob never reproduces it.</summary>
public static class ETags
{
    public static bool IsMultipart(string? etag) =>
        etag is not null && etag.Contains('-');

    /// <summary>The plain ETag of a seekable blob, hashed without buffering; the stream is rewound for sending the same bytes.</summary>
    public static async Task<string> ComputeAsync(Stream blob, CancellationToken ctk)
    {
        var hash = await MD5.HashDataAsync(blob, ctk);
        blob.Position = 0;
        return Convert.ToHexStringLower(hash);
    }
}
