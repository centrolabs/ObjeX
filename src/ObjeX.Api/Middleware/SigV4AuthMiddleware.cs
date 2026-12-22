using ObjeX.Api.Options;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Http.Features;
using System.Security.Cryptography;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ObjeX.Api.S3;
using ObjeX.Core.Models;
using ObjeX.Core.Utilities;
using ObjeX.Infrastructure.Data;

namespace ObjeX.Api.Middleware;

public class SigV4AuthMiddleware(RequestDelegate next, ILogger<SigV4AuthMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, ObjeXDbContext db)
    {
        SigV4Parser.ParsedSig? parsed;

        try
        {
            parsed = SigV4Parser.Parse(context.Request);
        }
        catch (SigV4Exception ex)
        {
            logger.LogWarning("SigV4 parse error: {Code} — {Message}", ex.Code, ex.Message);
            await WriteError(context, ex.Code, ex.Message, 400);
            return;
        }

        // POST Object (presigned POST): auth via form fields, not headers/query
        if (parsed is null && context.Request.Method == "POST" && context.Request.HasFormContentType)
        {
            await HandlePostObjectAuth(context, db);
            return;
        }

        if (parsed is null)
        {
            await WriteError(context, S3Errors.AccessDenied, "No credentials provided.", 403);
            return;
        }

        var credential = await db.S3Credentials
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.AccessKeyId == parsed.AccessKeyId, context.RequestAborted);

        var safeKeyId = parsed.AccessKeyId.Replace("\r", "").Replace("\n", "");

        if (credential is null)
        {
            logger.LogWarning("SigV4: unknown AccessKeyId {KeyId}", safeKeyId);
            await WriteError(context, S3Errors.InvalidAccessKeyId,
                "The AWS access key Id you provided does not exist.", 403);
            return;
        }

        var maxPresignedExpiry = context.Request.Query.ContainsKey("X-Amz-Expires")
            ? Math.Min((await db.SystemSettings.FindAsync([1], context.RequestAborted))?.PresignedUrlMaxExpirySeconds ?? AwsMaxPresignedExpirySeconds, AwsMaxPresignedExpirySeconds)
            : AwsMaxPresignedExpirySeconds;

        if (CheckTimestamp(context.Request, maxPresignedExpiry) is { } timestampError)
        {
            await WriteError(context, timestampError.Code, timestampError.Message, timestampError.Status);
            return;
        }

        var (valid, diag) = SigV4Signer.Verify(context.Request, parsed, credential.SecretAccessKey);

        if (!valid)
        {
            logger.LogWarning("SigV4: signature mismatch for {KeyId}", safeKeyId);
            var safeCanonical = diag!.CanonicalRequest?.Replace("\r", "").Replace("\n", "\\n");
            var safeSTS = diag.StringToSign?.Replace("\r", "").Replace("\n", "\\n");
            var safeExpected = diag.ExpectedSignature?.Replace("\r", "").Replace("\n", "");
            var safeClient = diag.ClientSignature?.Replace("\r", "").Replace("\n", "");
            logger.LogDebug(
                "SigV4 mismatch details for {KeyId}\n" +
                "=== Canonical Request ===\n{CR}\n" +
                "=== String to Sign ===\n{STS}\n" +
                "=== Expected: {Expected}  Got: {Got}",
                safeKeyId,
                safeCanonical,
                safeSTS,
                safeExpected,
                safeClient);

            await WriteError(context, S3Errors.SignatureDoesNotMatch,
                "The request signature we calculated does not match the signature you provided.", 403);
            return;
        }

        // x-amz-cf-id is added by CloudFront on the way to the origin; no client can sign it.
        if (context.Request.Headers.Keys.FirstOrDefault(h => h.StartsWith("x-amz-", StringComparison.OrdinalIgnoreCase)
                && !h.Equals("x-amz-cf-id", StringComparison.OrdinalIgnoreCase)
                && !parsed.SignedHeaders.Contains(h, StringComparer.OrdinalIgnoreCase)) is { } unsigned)
        {
            await WriteError(context, S3Errors.AccessDenied, $"There were headers present in the request which were not signed: {unsigned.ToLowerInvariant()}", 403);
            return;
        }

        if (!await VerifyPayloadHashAsync(context.Request))
        {
            logger.LogWarning("SigV4: payload hash mismatch for {KeyId}", safeKeyId);
            await WriteError(context, S3Errors.SignatureDoesNotMatch,
                "The payload hash does not match x-amz-content-sha256.", 400);
            return;
        }

        if (!await SetUserContextAsync(context, credential))
        {
            logger.LogWarning("SigV4: user account deactivated for {KeyId}", safeKeyId);
            await WriteError(context, S3Errors.AccessDenied, "Your account has been deactivated.", 403);
            return;
        }
        await UpdateLastUsedAsync(db, credential, context.RequestAborted);

        await next(context);
    }

    private async Task HandlePostObjectAuth(HttpContext context, ObjeXDbContext db)
    {
        // ReadFormAsync buffers the upload before we can check auth fields. This matches
        // AWS S3 behavior (credentials are form fields alongside the file). Upload size is
        // bounded by Kestrel's MaxRequestBodySize (Storage:MaxUploadBytes config).
        var maxUploadBytes = context.RequestServices.GetRequiredService<IOptions<StorageOptions>>().Value.MaxUploadBytes;
        context.Features.Set<IFormFeature>(new FormFeature(context.Request, S3Pipeline.PostObjectFormOptions(maxUploadBytes)));
        var form = await context.Request.ReadFormAsync(context.RequestAborted);

        var policyB64 = form["policy"].ToString();
        var signature = form["X-Amz-Signature"].ToString();
        var credentialStr = form["X-Amz-Credential"].ToString();
        var algorithm = form["X-Amz-Algorithm"].ToString();

        if (string.IsNullOrEmpty(policyB64) || string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(credentialStr))
        {
            await WriteError(context, S3Errors.AccessDenied, "No credentials provided.", 403);
            return;
        }

        if (algorithm != "AWS4-HMAC-SHA256")
        {
            await WriteError(context, S3Errors.InvalidArgument, "Only AWS4-HMAC-SHA256 is supported.", 400);
            return;
        }

        var credParts = credentialStr.Split('/');
        if (credParts.Length < 5)
        {
            await WriteError(context, S3Errors.InvalidAccessKeyId, "Invalid credential scope.", 400);
            return;
        }

        var accessKeyId = credParts[0];
        var safeKeyId = accessKeyId.Replace("\r", "").Replace("\n", "");
        var credential = await db.S3Credentials.AsNoTracking()
            .FirstOrDefaultAsync(c => c.AccessKeyId == accessKeyId, context.RequestAborted);

        if (credential is null)
        {
            logger.LogWarning("SigV4 POST: unknown AccessKeyId {KeyId}", safeKeyId);
            await WriteError(context, S3Errors.InvalidAccessKeyId,
                "The AWS access key Id you provided does not exist.", 403);
            return;
        }

        // Verify: HMAC-SHA256(signing_key, policy_base64) == signature
        var signingKey = SigV4Signer.DeriveSigningKey(credential.SecretAccessKey, credParts[1], credParts[2], credParts[3]);
        var expected = Convert.ToHexString(SigV4Signer.HmacSha256(signingKey,
            System.Text.Encoding.UTF8.GetBytes(policyB64))).ToLowerInvariant();

        if (!SigV4Signer.SignaturesEqual(expected, signature))
        {
            logger.LogWarning("SigV4 POST: signature mismatch for {KeyId}", safeKeyId);
            await WriteError(context, S3Errors.SignatureDoesNotMatch,
                "The request signature we calculated does not match the signature you provided.", 403);
            return;
        }

        if (!await SetUserContextAsync(context, credential))
        {
            logger.LogWarning("SigV4 POST: user account deactivated for {KeyId}", safeKeyId);
            await WriteError(context, S3Errors.AccessDenied, "Your account has been deactivated.", 403);
            return;
        }
        await UpdateLastUsedAsync(db, credential, context.RequestAborted);

        await next(context);
    }

    private static async Task<bool> SetUserContextAsync(HttpContext context, ObjeX.Core.Models.S3Credential credential)
    {
        var userManager = context.RequestServices.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(credential.UserId);
        if (user is null || user.IsDeactivated)
            return false;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, credential.UserId),
            new("s3_credential_id", credential.Id.ToString()),
            new("access_key_id", credential.AccessKeyId),
        };

        var roles = await userManager.GetRolesAsync(user);
        foreach (var role in roles)
            claims.Add(new Claim(ClaimTypes.Role, role));

        context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "SigV4"));
        return true;
    }

    // AWS rejects presigned URLs that live longer than a week; the Settings maximum can only lower this.
    private const int AwsMaxPresignedExpirySeconds = S3Conventions.MaxPresignExpirySeconds;

    /// <summary>Header-signed requests must be within ±15 minutes of now; presigned URLs live from X-Amz-Date for X-Amz-Expires seconds, capped by <paramref name="maxPresignedExpirySeconds"/>.</summary>
    private static (string Code, string Message, int Status)? CheckTimestamp(HttpRequest request, int maxPresignedExpirySeconds)
    {
        var raw = request.Headers["x-amz-date"].ToString().Trim();
        if (string.IsNullOrEmpty(raw))
            raw = request.Query["X-Amz-Date"].ToString().Trim();

        if (!DateTime.TryParseExact(raw, "yyyyMMdd'T'HHmmss'Z'",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal |
                System.Globalization.DateTimeStyles.AdjustToUniversal, out var signingTime))
            return (S3Errors.RequestExpired, "Request has expired. Check your system clock.", 403);

        var now = DateTime.UtcNow;

        if (request.Query.ContainsKey("X-Amz-Expires"))
        {
            if (!int.TryParse(request.Query["X-Amz-Expires"].ToString(), out var expiresSec)
                || expiresSec < 1 || expiresSec > maxPresignedExpirySeconds)
                return (S3Errors.AuthorizationQueryParametersError,
                    $"X-Amz-Expires must be between 1 and {maxPresignedExpirySeconds} seconds.", 400);

            return now >= signingTime && now <= signingTime.AddSeconds(expiresSec)
                ? null
                : (S3Errors.RequestExpired, "Request has expired.", 403);
        }

        return Math.Abs((now - signingTime).TotalMinutes) <= 15
            ? null
            : (S3Errors.RequestExpired, "Request has expired. Check your system clock.", 403);
    }

    private static async Task<bool> VerifyPayloadHashAsync(HttpRequest request)
    {
        var declared = request.Headers["x-amz-content-sha256"].ToString().Trim();

        if (string.IsNullOrEmpty(declared) ||
            declared.Equals("UNSIGNED-PAYLOAD", StringComparison.OrdinalIgnoreCase) ||
            declared.StartsWith("STREAMING-", StringComparison.OrdinalIgnoreCase))
            return true;

        // Buffering spills the body to a temp file, so only this branch pays for it: nothing else here reads the body.
        request.EnableBuffering();
        var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(request.Body)).ToLowerInvariant();
        request.Body.Position = 0;

        return string.Equals(declared, actualHash, StringComparison.OrdinalIgnoreCase);
    }

    // At most one write per credential per minute; a write per request would take a SQLite lock on every GET.
    private static async Task UpdateLastUsedAsync(ObjeXDbContext db, S3Credential credential, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (credential.LastUsedAt is { } last && now - last < TimeSpan.FromMinutes(1))
            return;

        try
        {
            await db.S3Credentials
                .Where(c => c.Id == credential.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), ct);
        }
        catch { /* non-critical */ }
    }

    private static Task WriteError(HttpContext context, string code, string message, int status)
        => S3Xml.WriteErrorAsync(context, code, message, status);
}
