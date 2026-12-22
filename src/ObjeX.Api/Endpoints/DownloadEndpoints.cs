using System.IO.Compression;
using System.Security.Claims;

using Microsoft.AspNetCore.Mvc;

using ObjeX.Core.Interfaces;
using ObjeX.Core.Utilities;

namespace ObjeX.Api.Endpoints;

public static class DownloadEndpoints
{
    static string GetCallerId(HttpContext ctx) =>
        ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    static bool IsPrivileged(HttpContext ctx) =>
        ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Manager");

    public static void MapDownloadEndpoints(this WebApplication app)
    {
        // Single-file download for the UI. The key comes from the path, or from ?key= where the path would hold a "." or ".." segment (FileHelper.ObjectUrl).
        var handler = async (
            string bucketName, string key, bool? download,
            HttpContext ctx, IMetadataService metadata, IObjectStorageService storage) =>
        {
            if (await metadata.GetBucketAsync(bucketName, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                return Results.NotFound();

            var obj = await metadata.GetObjectAsync(bucketName, key);
            if (obj is null)
                return Results.NotFound();

            var stream = await storage.RetrieveAsync(bucketName, key);

            // Multipart ETags hash the part MD5s, not the blob.
            if (ctx.Request.Headers.ContainsKey("x-objex-verify-integrity") && !ETags.IsMultipart(obj.ETag)
                && await ETags.ComputeAsync(stream, ctx.RequestAborted) is var computedETag && computedETag != obj.ETag)
            {
                await stream.DisposeAsync();
                return Results.Problem($"Integrity check failed: stored ETag {obj.ETag} does not match computed {computedETag}.", statusCode: 500);
            }

            var mediaType = InlineMediaTypes.MediaType(obj.ContentType);
            var inline = download != true && InlineMediaTypes.IsInlineSafe(mediaType);

            var contentType = inline ? obj.ContentType : "application/octet-stream";
            var fileName = inline ? null : Path.GetFileName(key);

            // Chrome's PDF viewer does not render inside a sandboxed document, and a PDF cannot script the parent DOM.
            if (inline && mediaType != "application/pdf")
                ctx.Response.Headers["Content-Security-Policy"] = "sandbox";

            var entityTag = new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{obj.ETag}\"");
            return Results.File(stream, contentType,
                fileDownloadName: fileName,
                lastModified: DateTime.SpecifyKind(obj.UpdatedAt, DateTimeKind.Utc), // SQLite returns Kind Unspecified
                entityTag: entityTag,
                enableRangeProcessing: true);
        };
        app.MapGet("/api/objects/{bucketName}/{*key}", handler).RequireAuthorization();
        app.MapGet("/api/objects/{bucketName}", handler).RequireAuthorization();

        // ZIP of a folder or the bucket. Its own path, so an object named "download" stays an object.
        app.MapGet("/api/zip/{bucketName}", async (string bucketName, string? prefix, HttpContext ctx, IMetadataService metadata,
            IObjectStorageService storage, ILogger<IObjectStorageService> logger) =>
        {
            if (await metadata.GetBucketAsync(bucketName, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                return Results.NotFound();
            var listed = await metadata.ListObjectsAsync(bucketName, prefix, delimiter: null);
            var zipName = string.IsNullOrEmpty(prefix) ? $"{bucketName}.zip" : $"{prefix.TrimEnd('/')}.zip";
            await WriteZipAsync(ctx, storage, logger, bucketName, listed.Objects.Where(o => !o.Key.EndsWith('/')).ToList(), zipName);
            return Results.Empty;
        }).RequireAuthorization();

        // ZIP of a selection: a form post, because a few hundred keys outgrow a URL. One key per line (browsers send CRLF); keys hold no line break.
        app.MapPost("/api/zip/{bucketName}", async (string bucketName, [FromForm] string keys, HttpContext ctx, IMetadataService metadata,
            IObjectStorageService storage, ILogger<IObjectStorageService> logger) =>
        {
            if (await metadata.GetBucketAsync(bucketName, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                return Results.NotFound();
            // One at a time: the scoped DbContext does not allow concurrent queries, which Npgsql would run.
            var files = new List<Core.Models.BlobObject>();
            foreach (var key in keys.Split(["\r\n", "\n"], StringSplitOptions.None).Distinct())
                if (await metadata.GetObjectAsync(bucketName, key) is { } o && !o.Key.EndsWith('/'))
                    files.Add(o);
            await WriteZipAsync(ctx, storage, logger, bucketName, files, "selection.zip");
            return Results.Empty;
        }).RequireAuthorization();
    }

    private static async Task WriteZipAsync(HttpContext ctx, IObjectStorageService storage, ILogger logger,
        string bucketName, List<Core.Models.BlobObject> files, string zipName)
    {
        // ZipArchive.Dispose() writes data descriptors and central directory synchronously —
        // Kestrel blocks sync IO by default, so we must opt in for this endpoint.
        var syncIoFeature = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpBodyControlFeature>();
        if (syncIoFeature is not null) syncIoFeature.AllowSynchronousIO = true;

        ctx.Response.ContentType = "application/zip";
        ctx.Response.Headers["Content-Disposition"] = $"attachment; filename=\"{zipName}\"";

        using (var zip = new ZipArchive(ctx.Response.Body, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var obj in files)
            {
                try
                {
                    await using var fileStream = await storage.RetrieveAsync(bucketName, obj.Key);
                    var entry = zip.CreateEntry(ZipEntryName(obj.Key), CompressionLevel.Fastest);
                    using var entryStream = entry.Open();
                    await fileStream.CopyToAsync(entryStream, ctx.RequestAborted);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Skipping {Key} in ZIP download — blob missing or unreadable", obj.Key);
                }
            }
        }

        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }

    // A key may contain ".." or "\"; unzip tools would resolve those against the extraction folder.
    private static string ZipEntryName(string key) =>
        string.Join('/', key.Split('/', '\\').Where(s => s is not ("" or "." or "..")));
}
