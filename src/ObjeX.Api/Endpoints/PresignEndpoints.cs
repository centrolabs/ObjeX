using System.Security.Claims;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using ObjeX.Core.Interfaces;
using ObjeX.Core.Utilities;
using ObjeX.Infrastructure.Data;
using ObjeX.Infrastructure.Options;

namespace ObjeX.Api.Endpoints;

public static class PresignEndpoints
{
    public static void MapPresignEndpoints(this WebApplication app)
    {
        app.MapGet("/api/presign/{bucket}/{*key}", async (
            string bucket, string key,
            int? expires, string? method,
            HttpContext ctx,
            ObjeXDbContext db,
            IMetadataService metadata,
            IOptions<S3Options> s3Options) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            var isPrivileged = ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Manager");

            if (await metadata.GetBucketAsync(bucket, isPrivileged ? null : userId) is null)
                return Results.Problem("You do not own this bucket.", statusCode: 403);
            var credential = await db.S3Credentials
                .AsNoTracking()
                .Where(c => c.UserId == userId)
                .OrderBy(c => c.CreatedAt)
                .FirstOrDefaultAsync();

            if (credential is null)
                return Results.BadRequest(new { error = "No S3 credential found. Create one in Settings." });

            var settings       = await db.SystemSettings.FindAsync(1);
            var defaultExpiry  = settings?.PresignedUrlDefaultExpirySeconds ?? 3600;
            var maxExpiry      = Math.Min(settings?.PresignedUrlMaxExpirySeconds ?? S3Conventions.MaxPresignExpirySeconds, S3Conventions.MaxPresignExpirySeconds);
            var expiresSeconds = Math.Clamp(expires ?? defaultExpiry, 1, maxExpiry);
            var s3BaseUrl = s3Options.Value.PublicUrl;

            var httpMethod = method?.ToUpperInvariant() switch
            {
                "PUT" => "PUT",
                _ => "GET"
            };

            var url = PresignedUrlGenerator.Generate(
                s3BaseUrl, bucket, key,
                credential.AccessKeyId, credential.SecretAccessKey,
                expiresSeconds, method: httpMethod);

            return Results.Ok(new { url });
        }).RequireAuthorization();
    }
}
