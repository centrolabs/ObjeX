using System.Security.Claims;
using System.Text.Json;
using System.Xml.Linq;

using Microsoft.Extensions.Options;

using ObjeX.Api.S3;
using ObjeX.Core.Interfaces;
using ObjeX.Core.Models;
using ObjeX.Core.Utilities;
using ObjeX.Core.Validation;
using ObjeX.Infrastructure.Data;
using ObjeX.Infrastructure.Options;

namespace ObjeX.Api.Endpoints.S3Endpoints;

public static class S3PostObjectEndpoint
{
    static string GetCallerId(HttpContext ctx) =>
        ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    static bool IsPrivileged(HttpContext ctx) =>
        ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Manager");

    public static void MapS3PostObjectEndpoints(this RouteGroupBuilder s3)
    {
        // POST /{bucket} dispatches: ?delete → batch delete, otherwise → POST Object upload
        s3.MapPost("/{bucket}", async (string bucket, HttpRequest request, HttpContext ctx,
            IStorageSpaceService space, IOptions<S3Options> s3Options,
            IMetadataService metadata, IObjectStorageService storage,
            ObjeXDbContext db) =>
        {
            if (request.Query.ContainsKey("delete") || request.QueryString.Value?.Contains("delete") == true)
                return await HandleDeleteObjects(bucket, request, ctx, metadata, storage);
            return await HandlePostObject(bucket, request, ctx, space, s3Options.Value, metadata, storage, db);
        }).DisableAntiforgery();

        // POST / (bucketEndpoint mode: bucket is in form fields, not in URL)
        s3.MapPost("/", (HttpRequest request, HttpContext ctx,
            IStorageSpaceService space, IOptions<S3Options> s3Options,
            IMetadataService metadata, IObjectStorageService storage,
            ObjeXDbContext db) =>
            HandlePostObject(null, request, ctx, space, s3Options.Value, metadata, storage, db))
            .DisableAntiforgery();
    }

    private static async Task<IResult> HandlePostObject(
        string? bucket,
        HttpRequest request,
        HttpContext ctx,
        IStorageSpaceService space,
        S3Options s3Options,
        IMetadataService metadata,
        IObjectStorageService storage,
        ObjeXDbContext db)
    {
        if (!request.HasFormContentType)
            return S3Xml.Error(S3Errors.InvalidArgument, "POST Object requires multipart/form-data.");

        var form = await request.ReadFormAsync(ctx.RequestAborted);

        var key = form["key"].ToString();
        var policyB64 = form["policy"].ToString();

        if (string.IsNullOrEmpty(key))
            return S3Xml.Error(S3Errors.InvalidArgument, "Missing required form field: key.");

        if (string.IsNullOrEmpty(policyB64))
            return S3Xml.Error(S3Errors.AccessDenied, "POST Object requires a policy document.", 403);

        // Resolve bucket: from route param or form field
        if (string.IsNullOrEmpty(bucket))
            bucket = form["bucket"].ToString();
        if (string.IsNullOrEmpty(bucket))
            return S3Xml.Error(S3Errors.InvalidArgument, "Could not determine bucket name. Provide it in the URL or as a 'bucket' form field.");

        var policyError = ValidatePolicy(policyB64, bucket, key, form);
        if (policyError is not null)
            return S3Xml.Error(S3Errors.AccessDenied, policyError, 403);

        if (S3Subresources.UnsupportedFields(form) is { } unsupported)
            return unsupported;

        if (ObjectKeyValidator.GetValidationError(key) is { } keyError)
            return S3Xml.Error(S3Errors.InvalidArgument, keyError);

        if (await metadata.GetBucketAsync(bucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
            return S3Xml.Error(S3Errors.NoSuchBucket, "The specified bucket does not exist.", 404);

        var file = form.Files.FirstOrDefault();
        if (file is null || file.Length == 0)
            return S3Xml.Error(S3Errors.InvalidArgument, "No file provided.");

        if (!space.Get().Fits(file.Length))
            return S3Xml.Error(S3Errors.EntityTooLarge, "Insufficient disk space.", 507);

        var quotaError = await StorageQuota.CheckAsync(ctx, bucket, key, file.Length);
        if (quotaError is not null) return quotaError;

        var contentType = form["Content-Type"].ToString();
        if (string.IsNullOrEmpty(contentType))
            contentType = file.ContentType ?? "application/octet-stream";

        // Extract x-amz-meta-* from form fields
        var meta = new Dictionary<string, string>();
        foreach (var field in form.Where(f => f.Key.StartsWith("x-amz-meta-", StringComparison.OrdinalIgnoreCase)))
            meta[field.Key.ToLowerInvariant()] = field.Value.ToString();
        var customMetadata = meta.Count > 0 ? System.Text.Json.JsonSerializer.Serialize(meta) : null;

        await using var fileStream = file.OpenReadStream();
        await using var hashingStream = new HashingStream(fileStream);
        await using var staged = await storage.StageAsync(bucket, key, hashingStream, ctx.RequestAborted);
        var size = staged.Size;
        var etag = hashingStream.GetETag();

        var postQuotaError = await StorageQuota.WriteAsync(ctx, bucket, key, size, async () =>
        {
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
        if (postQuotaError is not null)
            return postQuotaError;

        ctx.Response.Headers.ETag = $"\"{etag}\"";
        ctx.Response.Headers.Location = $"{s3Options.PublicUrl}/{bucket}/{key}";
        return Results.StatusCode(204);
    }

    private static async Task<IResult> HandleDeleteObjects(
        string bucket,
        HttpRequest request,
        HttpContext ctx,
        IMetadataService metadata,
        IObjectStorageService storage)
    {
        if (await metadata.GetBucketAsync(bucket, IsPrivileged(ctx) ? null : GetCallerId(ctx)) is null)
            return S3Xml.Error(S3Errors.NoSuchBucket, "The specified bucket does not exist.", 404);

        if (!ContentMd5.TryParse(request.Headers.ContentMD5, out var expectedMd5))
            return S3Xml.Error(S3Errors.InvalidDigest, "The Content-MD5 you specified is not valid.");

        // AWS requires Content-MD5 here; ObjeX only verifies it when the client sends it.
        var body = request.Body;
        if (expectedMd5 is not null)
        {
            var buffered = new MemoryStream();
            await request.Body.CopyToAsync(buffered, ctx.RequestAborted);
            if (!ContentMd5.Matches(expectedMd5, ContentMd5.ComputeHex(buffered.GetBuffer().AsSpan(0, (int)buffered.Length))))
                return S3Xml.Error(S3Errors.BadDigest, "The Content-MD5 you specified did not match what we received.");
            buffered.Position = 0;
            body = buffered;
        }

        // PreserveWhitespace keeps whitespace-only keys such as " ", which S3 accepts.
        XDocument doc;
        try { doc = await XDocument.LoadAsync(body, LoadOptions.PreserveWhitespace, ctx.RequestAborted); }
        catch { return S3Xml.Error(S3Errors.MalformedXML, "The XML you provided was not well-formed."); }

        var keys = doc.Descendants()
            .Where(e => e.Name.LocalName == "Key")
            .Select(e => e.Value)
            .Where(k => !string.IsNullOrEmpty(k))
            .ToList();

        if (keys.Count == 0)
            return S3Xml.Error(S3Errors.MalformedXML, "No keys specified.");

        if (keys.Count > 1000)
            return S3Xml.Error(S3Errors.MalformedXML, "The batch delete request may contain a maximum of 1000 keys.");

        var deleted = new List<string>();
        var errors = new List<(string Key, string Code, string Message)>();

        // The rows go in one transaction, so a failure is reported for every key of the batch.
        try
        {
            await ObjectDeletion.DeleteManyAsync(ctx, metadata, storage, bucket, keys, GetCallerId(ctx));
            deleted.AddRange(keys);
        }
        catch (Exception ex)
        {
            errors.AddRange(keys.Select(key => (key, S3Errors.InternalError, ex.Message)));
        }

        return S3Xml.DeleteResult(deleted, errors);
    }

    private static JsonDocument? TryParsePolicy(byte[] policyBytes)
    {
        try { return JsonDocument.Parse(policyBytes); }
        catch (JsonException) { return null; }
    }

    // A value of the wrong JSON type (a number for a field, a string for a length) is a refusal, never a 500.
    private static string? ValidatePolicy(string policyB64, string bucket, string key, IFormCollection form)
    {
        try { return CheckPolicy(policyB64, bucket, key, form); }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException) { return "Invalid policy document."; }
    }

    private static string? CheckPolicy(string policyB64, string bucket, string key, IFormCollection form)
    {
        byte[] policyBytes;
        try { policyBytes = Convert.FromBase64String(policyB64); }
        catch { return "Invalid policy encoding."; }

        using var policy = TryParsePolicy(policyBytes);
        if (policy is null)
            return "Invalid policy document.";

        // A policy without a usable expiration would stay valid forever once it leaks, so AWS requires the field.
        if (!policy.RootElement.TryGetProperty("expiration", out var expProp)
            || !DateTime.TryParse(expProp.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                   System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                   out var expiration))
            return "Policy is missing a valid expiration.";

        if (DateTime.UtcNow > expiration)
            return "Policy has expired.";

        if (!policy.RootElement.TryGetProperty("conditions", out var conditions))
            return "Policy missing conditions.";

        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var condition in conditions.EnumerateArray())
        {
            if (condition.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in condition.EnumerateObject())
                {
                    var fieldName = prop.Name;
                    var expected = prop.Value.GetString() ?? "";
                    covered.Add(fieldName);

                    var actual = fieldName.Equals("bucket", StringComparison.OrdinalIgnoreCase)
                        ? bucket
                        : fieldName.Equals("key", StringComparison.OrdinalIgnoreCase)
                            ? key
                            : form[fieldName].ToString();

                    if (!string.Equals(actual, expected, StringComparison.Ordinal))
                        return $"Policy condition not met for '{fieldName}'.";
                }
            }
            else if (condition.ValueKind == JsonValueKind.Array)
            {
                var items = condition.EnumerateArray().ToList();
                if (items.Count < 2) continue;

                var op = items[0].GetString() ?? "";

                if (op.Equals("content-length-range", StringComparison.OrdinalIgnoreCase) && items.Count >= 3)
                {
                    var min = items[1].GetInt64();
                    var max = items[2].GetInt64();
                    var f = form.Files.FirstOrDefault();
                    if (f is not null && (f.Length < min || f.Length > max))
                        return $"File size {f.Length} outside allowed range [{min}, {max}].";
                    continue;
                }

                if (items.Count < 3) continue;
                var fieldRef = items[1].GetString() ?? "";
                var value = items[2].GetString() ?? "";

                var field = fieldRef.StartsWith('$') ? fieldRef[1..] : fieldRef;
                covered.Add(field);
                var actual = field.Equals("bucket", StringComparison.OrdinalIgnoreCase)
                    ? bucket
                    : field.Equals("key", StringComparison.OrdinalIgnoreCase)
                        ? key
                        : form[field].ToString();

                if (op.Equals("eq", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(actual, value, StringComparison.Ordinal))
                        return $"Policy condition not met: {field} must equal '{value}'.";
                }
                else if (op.Equals("starts-with", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(value) && !actual.StartsWith(value, StringComparison.Ordinal))
                        return $"Policy condition not met: {field} must start with '{value}'.";
                }
            }
        }

        // As on S3, a field the policy does not mention is refused, so a signed form cannot carry extra settings.
        var unconditioned = form.Keys.FirstOrDefault(f => !covered.Contains(f) && !IsExemptFromPolicy(f));
        return unconditioned is null ? null : $"Form field '{unconditioned}' is not covered by a policy condition.";
    }

    private static bool IsExemptFromPolicy(string field) =>
        field.StartsWith("x-ignore-", StringComparison.OrdinalIgnoreCase)
        || field.ToLowerInvariant() is "policy" or "x-amz-signature" or "x-amz-algorithm" or "x-amz-credential" or "x-amz-date";
}
