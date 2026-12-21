using System.Security.Claims;

using Microsoft.EntityFrameworkCore;

using ObjeX.Api.S3;
using ObjeX.Core.Interfaces;
using ObjeX.Core.Models;
using ObjeX.Core.Utilities;
using ObjeX.Core.Validation;
using ObjeX.Infrastructure.Storage;

namespace ObjeX.Api.Endpoints.S3Endpoints;

public static class S3ObjectEndpoint
{
    static string GetCallerId(HttpContext ctx) =>
        ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    static bool IsPrivileged(HttpContext ctx) =>
        ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Manager");

    /// <summary>x-amz-copy-source is "bucket/key", URL-encoded, optionally with ?versionId=; ObjeX has one version per key.</summary>
    static bool TryParseCopySource(string header, out string bucket, out string key)
    {
        var decoded = Uri.UnescapeDataString(header.Split('?')[0]).TrimStart('/');
        var slash = decoded.IndexOf('/');
        (bucket, key) = slash < 1 ? ("", "") : (decoded[..slash], decoded[(slash + 1)..]);
        return slash >= 1;
    }

    public static void MapS3ObjectEndpoints(this RouteGroupBuilder s3)
    {
        s3.MapPut("/{bucket}/{*key}", async (
            string bucket,
            string key,
            HttpRequest request,
            HttpContext ctx,
            IStorageSpaceService space,
            IMetadataService metadata,
            IObjectStorageService storage,
            FileSystemStorageService fs,
            Infrastructure.Data.ObjeXDbContext db) =>
        {
            if (S3Subresources.IsUnsupportedOnObject(request))
                return S3Subresources.NotImplemented();

            // Multipart UploadPart: PUT /{bucket}/{*key}?partNumber=N&uploadId=X
            if (request.Query.TryGetValue("partNumber", out var pnStr) &&
                request.Query.TryGetValue("uploadId", out var uIdStr))
            {
                if (!int.TryParse(pnStr, out var partNumber) || partNumber < 1 || partNumber > 10000)
                    return S3Xml.Error(S3Errors.InvalidArgument, "Part number must be between 1 and 10000.");

                if (!Guid.TryParse(uIdStr, out var uploadId))
                    return S3Xml.Error(S3Errors.NoSuchUpload, "The specified upload does not exist.", 404);

                var upload = await db.MultipartUploads.AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == uploadId && u.BucketName == bucket && u.Key == key);

                if (upload is null)
                    return S3Xml.Error(S3Errors.NoSuchUpload, "The specified upload does not exist.", 404);

                if (!IsPrivileged(ctx) && upload.InitiatedByUserId != GetCallerId(ctx))
                    return S3Xml.Error(S3Errors.NoSuchUpload, "The specified upload does not exist.", 404);

                // A copied part is checked below, once its range length is known.
                if (!request.Headers.ContainsKey("x-amz-copy-source") && !space.Get().Fits(S3RequestBody.DecodedContentLength(request) ?? 0))
                    return S3Xml.Error(S3Errors.EntityTooLarge, "Insufficient disk space.", 507);

                if (!ContentMd5.TryParse(request.Headers.ContentMD5, out var expectedPartMd5))
                    return S3Xml.Error(S3Errors.InvalidDigest, "The Content-MD5 you specified is not valid.");

                // UploadPartCopy: the part comes from an existing object, optionally a byte range of it.
                var partCopySource = request.Headers["x-amz-copy-source"].ToString();
                LimitedStream? copiedRange = null;
                if (partCopySource.Length > 0)
                {
                    if (!TryParseCopySource(partCopySource, out var srcBucket, out var srcKey))
                        return S3Xml.Error(S3Errors.InvalidArgument, "Invalid x-amz-copy-source format.");
                    if (await metadata.GetBucketAsync(srcBucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                        return S3Xml.Error(S3Errors.NoSuchBucket, $"Source bucket '{srcBucket}' does not exist.", 404);
                    if (await metadata.GetObjectAsync(srcBucket, srcKey) is not { } srcObj)
                        return S3Xml.Error(S3Errors.NoSuchKey, "The specified source key does not exist.", 404);
                    if (Preconditions.CheckCopySource(request, srcObj) is { } partConditionFailed)
                        return partConditionFailed;
                    if (CopySourceRange.TryParse(request.Headers["x-amz-copy-source-range"], srcObj.Size, out var first, out var length) is { } rangeError)
                        return rangeError;
                    if (!space.Get().Fits(length))
                        return S3Xml.Error(S3Errors.EntityTooLarge, "Insufficient disk space.", 507);

                    var source = await storage.RetrieveAsync(srcBucket, srcKey, ctx.RequestAborted);
                    source.Seek(first, SeekOrigin.Begin);
                    copiedRange = new LimitedStream(source, length);
                }

                await using var copiedRangeScope = copiedRange;
                await using var stagedPart = await fs.StagePartAsync(uploadId, partNumber, copiedRange ?? S3RequestBody.Decoded(request), request.HttpContext.RequestAborted);
                var partEtag = stagedPart.ETag;

                if (!ContentMd5.Matches(expectedPartMd5, partEtag))
                    return S3Xml.Error(S3Errors.BadDigest, "The Content-MD5 you specified did not match what we received.");

                var partSize = stagedPart.Size;
                var partPath = await stagedPart.CommitAsync(request.HttpContext.RequestAborted);

                // Upsert: replace existing part with same number if re-uploaded
                var existing = await db.MultipartUploadParts
                    .FirstOrDefaultAsync(p => p.UploadId == uploadId && p.PartNumber == partNumber);

                if (existing is not null)
                {
                    existing.ETag = partEtag;
                    existing.Size = partSize;
                    existing.StoragePath = partPath;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    db.MultipartUploadParts.Add(new MultipartUploadPart
                    {
                        UploadId = uploadId,
                        PartNumber = partNumber,
                        ETag = partEtag,
                        Size = partSize,
                        StoragePath = partPath
                    });
                }

                await db.SaveChangesAsync();

                if (copiedRange is not null)
                    return S3Xml.CopyPartResult(partEtag, DateTime.UtcNow);

                request.HttpContext.Response.Headers.ETag = $"\"{partEtag}\"";
                return Results.StatusCode(200);
            }

            // CopyObject: PUT /{bucket}/{*key} with x-amz-copy-source header
            var copySource = request.Headers["x-amz-copy-source"].ToString();
            if (!string.IsNullOrEmpty(copySource))
            {
                if (ObjectKeyValidator.GetValidationError(key) is { } destKeyError)
                    return S3Xml.Error(S3Errors.InvalidArgument, destKeyError);

                if (!TryParseCopySource(copySource, out var srcBucket, out var srcKey))
                    return S3Xml.Error(S3Errors.InvalidArgument, "Invalid x-amz-copy-source format.");
                var replaceMetadata = string.Equals(request.Headers["x-amz-metadata-directive"], "REPLACE", StringComparison.OrdinalIgnoreCase);

                if (srcBucket == bucket && srcKey == key && !replaceMetadata)
                    return S3Xml.Error(S3Errors.InvalidRequest,
                        "This copy request is illegal because it is trying to copy an object to itself without changing the object's metadata.");

                if (await metadata.GetBucketAsync(srcBucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                    return S3Xml.Error(S3Errors.NoSuchBucket, $"Source bucket '{srcBucket}' does not exist.", 404);

                var srcObj = await metadata.GetObjectAsync(srcBucket, srcKey);
                if (srcObj is null)
                    return S3Xml.Error(S3Errors.NoSuchKey, "The specified source key does not exist.", 404);

                if (Preconditions.CheckCopySource(request, srcObj) is { } copyConditionFailed)
                    return copyConditionFailed;

                if (await metadata.GetBucketAsync(bucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                    return S3Xml.Error(S3Errors.NoSuchBucket, "The destination bucket does not exist.", 404);

                if (!space.Get().Fits(srcObj.Size))
                    return S3Xml.Error(S3Errors.EntityTooLarge, "Insufficient disk space.", 507);

                var copyQuotaError = await StorageQuota.CheckAsync(ctx, bucket, key, srcObj.Size);
                if (copyQuotaError is not null) return copyQuotaError;

                var srcStream = await storage.RetrieveAsync(srcBucket, srcKey, ctx.RequestAborted);
                await using var copyHashStream = new HashingStream(srcStream);
                await using var copied = await storage.StageAsync(bucket, key, copyHashStream, ctx.RequestAborted);
                var destEtag = copyHashStream.GetETag();

                var copyPostQuotaError = await StorageQuota.WriteAsync(ctx, bucket, key, copied.Size, async () =>
                {
                    var destPath = await copied.CommitAsync(ctx.RequestAborted);
                    await metadata.SaveObjectAsync(new BlobObject
                    {
                        BucketName = bucket,
                        Key = key,
                        Size = copied.Size,
                        ContentType = replaceMetadata ? request.ContentType ?? "application/octet-stream" : srcObj.ContentType,
                        ETag = destEtag,
                        StoragePath = destPath,
                        CustomMetadata = replaceMetadata ? ObjectHeaders.Extract(request.Headers) : srcObj.CustomMetadata
                    }, GetCallerId(ctx));
                });
                if (copyPostQuotaError is not null)
                    return copyPostQuotaError;

                return S3Xml.CopyObjectResult(destEtag, DateTime.UtcNow);
            }

            if (ObjectKeyValidator.GetValidationError(key) is { } keyError)
                return S3Xml.Error(S3Errors.InvalidArgument, keyError);

            if (await metadata.GetBucketAsync(bucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                return S3Xml.Error(S3Errors.NoSuchBucket, "The specified bucket does not exist.", 404);

            if (!space.Get().Fits(S3RequestBody.DecodedContentLength(request) ?? 0))
                return S3Xml.Error(S3Errors.EntityTooLarge, "Insufficient disk space.", 507);

            if (await Preconditions.CheckWriteAsync(request, metadata, bucket, key) is { } conditionFailed)
                return conditionFailed;

            // Pre-check with Content-Length if available; catches already-over-quota early
            var quotaError = await StorageQuota.CheckAsync(ctx, bucket, key, S3RequestBody.DecodedContentLength(request) ?? 0);
            if (quotaError is not null) return quotaError;

            if (!ContentMd5.TryParse(request.Headers.ContentMD5, out var expectedMd5))
                return S3Xml.Error(S3Errors.InvalidDigest, "The Content-MD5 you specified is not valid.");

            var contentType = request.ContentType ?? "application/octet-stream";
            var customMetadata = ObjectHeaders.Extract(request.Headers);

            var bodyStream = S3RequestBody.Decoded(request);

            await using var hashingStream = new HashingStream(bodyStream);
            await using var staged = await storage.StageAsync(bucket, key, hashingStream, ctx.RequestAborted);
            var size = staged.Size;
            var etag = hashingStream.GetETag();

            if (!ContentMd5.Matches(expectedMd5, etag))
                return S3Xml.Error(S3Errors.BadDigest, "The Content-MD5 you specified did not match what we received.");

            // The real size behind the owner's gate: chunked bodies have no Content-Length, and parallel writes all passed the pre-check.
            IResult? lostRace = null;
            var postQuotaError = await StorageQuota.WriteAsync(ctx, bucket, key, size, async () =>
            {
                if ((lostRace = await Preconditions.CheckWriteAsync(request, metadata, bucket, key)) is not null)
                    return;
                var storagePath = await staged.CommitAsync(ctx.RequestAborted);
                await metadata.SaveObjectAsync(new BlobObject
                {
                    BucketName = bucket,
                    Key = key,
                    Size = size,
                    ContentType = contentType,
                    ETag = etag,
                    StoragePath = storagePath,
                    CustomMetadata = customMetadata
                }, GetCallerId(ctx));
            });
            if ((postQuotaError ?? lostRace) is { } refused)
                return refused;

            ctx.Response.Headers.ETag = $"\"{etag}\"";
            return Results.Ok();
        });

        s3.MapGet("/{bucket}/{*key}", async (
            string bucket,
            string key,
            bool? download,
            HttpRequest request,
            HttpContext ctx,
            IMetadataService metadata,
            IObjectStorageService storage,
            Infrastructure.Data.ObjeXDbContext db) =>
        {
            if (S3Subresources.IsUnsupportedOnObject(request, allowTagging: true))
                return S3Subresources.NotImplemented();

            // ListParts: GET /{bucket}/{*key}?uploadId=X
            if (request.Query.TryGetValue("uploadId", out var listPartsUploadId))
                return await S3MultipartEndpoint.HandleListParts(bucket, key, listPartsUploadId!, db, ctx);

            if (ObjectKeyValidator.GetValidationError(key) is { } keyError)
                return S3Xml.Error(S3Errors.InvalidArgument, keyError);

            if (await metadata.GetBucketAsync(bucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                return S3Xml.Error(S3Errors.NoSuchBucket, "The specified bucket does not exist.", 404);

            var obj = await metadata.GetObjectAsync(bucket, key);
            if (obj is null)
                return S3Xml.Error(S3Errors.NoSuchKey, "The specified key does not exist.", 404);

            // Objects carry no tags; aws s3 cp reads the empty set before a multipart copy.
            if (request.Query.ContainsKey("tagging"))
                return S3Xml.EmptyTagging();

            ObjectHeaders.Apply(ctx.Response, obj.CustomMetadata);

            var stream = await storage.RetrieveAsync(bucket, key, ctx.RequestAborted);

            // Opt-in integrity check of the stream that is sent. Multipart ETags hash the part MD5s, not the blob.
            if (request.Headers.ContainsKey("x-objex-verify-integrity") && !ETags.IsMultipart(obj.ETag)
                && await ETags.ComputeAsync(stream, ctx.RequestAborted) is var computedETag && computedETag != obj.ETag)
            {
                await stream.DisposeAsync();
                return S3Xml.Error(S3Errors.InternalError,
                    $"Integrity check failed: stored ETag {obj.ETag} does not match computed {computedETag}.", 500);
            }

            var fileName = Path.GetFileName(obj.Key);

            var overriddenType = ObjectHeaders.ApplyOverrides(request, ctx.Response);

            // ?download=true forces browser download regardless of content type
            var contentType = download == true ? "application/octet-stream" : overriddenType ?? obj.ContentType;
            var downloadName = download == true ? fileName : null;
            var entityTag = new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{obj.ETag}\"");

            // enableRangeProcessing: true — S3 clients (AWS CLI) use Range requests for parallel
            // multipart downloads; without this the full file is returned for every Range request
            // and the client concatenates them, producing a file N× the expected size.
            return Results.File(stream, contentType,
                fileDownloadName: downloadName,
                lastModified: DateTime.SpecifyKind(obj.UpdatedAt, DateTimeKind.Utc), // SQLite returns Kind Unspecified
                entityTag: entityTag,
                enableRangeProcessing: true);
        });

        s3.MapMethods("/{bucket}/{*key}", ["HEAD"], async (
            string bucket,
            string key,
            HttpContext ctx,
            IMetadataService metadata) =>
        {
            if (await metadata.GetBucketAsync(bucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                return S3Xml.Error(S3Errors.NoSuchKey, "The specified key does not exist.", 404);

            var obj = await metadata.GetObjectAsync(bucket, key);
            if (obj is null)
                return S3Xml.Error(S3Errors.NoSuchKey, "The specified key does not exist.", 404);

            ctx.Response.Headers.ETag = $"\"{obj.ETag}\"";
            ctx.Response.Headers.ContentLength = obj.Size;
            ctx.Response.Headers.ContentType = obj.ContentType;
            ctx.Response.Headers.LastModified = obj.UpdatedAt.ToString("R");
            ObjectHeaders.Apply(ctx.Response, obj.CustomMetadata);
            return Results.Ok();
        });

        s3.MapDelete("/{bucket}/{*key}", async (
            string bucket,
            string key,
            HttpRequest request,
            HttpContext ctx,
            IMetadataService metadata,
            IObjectStorageService storage,
            FileSystemStorageService fs,
            Infrastructure.Data.ObjeXDbContext db) =>
        {
            if (S3Subresources.IsUnsupportedOnObject(request))
                return S3Subresources.NotImplemented();

            if (await metadata.GetBucketAsync(bucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
                return Results.StatusCode(204); // S3 spec: DELETE is idempotent, non-owned = treat as non-existent

            // Multipart Abort: DELETE /{bucket}/{*key}?uploadId=X
            if (request.Query.TryGetValue("uploadId", out var uIdStr))
            {
                if (!Guid.TryParse(uIdStr, out var uploadId))
                    return S3Xml.Error(S3Errors.NoSuchUpload, "The specified upload does not exist.", 404);

                var upload = await db.MultipartUploads
                    .FirstOrDefaultAsync(u => u.Id == uploadId && u.BucketName == bucket && u.Key == key);

                if (upload is null)
                    return S3Xml.Error(S3Errors.NoSuchUpload, "The specified upload does not exist.", 404);

                await fs.DeletePartsAsync(uploadId);
                db.MultipartUploads.Remove(upload);
                await db.SaveChangesAsync();
                return Results.StatusCode(204);
            }

            // S3 spec: DELETE returns 204 even if object does not exist
            if (await metadata.ExistsObjectAsync(bucket, key, ctx.RequestAborted))
                await ObjectDeletion.DeleteAsync(ctx, metadata, storage, bucket, key, GetCallerId(ctx));
            return Results.StatusCode(204);
        });
    }
}
