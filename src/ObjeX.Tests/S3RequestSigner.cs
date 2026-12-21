using System.Security.Cryptography;
using System.Text;

namespace ObjeX.Tests;

/// <summary>
/// Minimal AWS SigV4 header signer for test HTTP requests.
/// Signs host and every x-amz-* header present, as the SDKs do; headers added afterwards stay unsigned.
/// </summary>
public static class S3RequestSigner
{
    private const string Region = "us-east-1";
    private const string Service = "s3";

    public static void SignRequest(HttpRequestMessage request, string accessKeyId, string secretAccessKey, byte[]? body = null, string? contentSha256 = null)
        => SignRequestWithTimestamp(request, accessKeyId, secretAccessKey, DateTime.UtcNow, body, contentSha256);

    /// <param name="contentSha256">Overrides the x-amz-content-sha256 value, e.g. STREAMING-UNSIGNED-PAYLOAD-TRAILER for aws-chunked bodies.</param>
    public static void SignRequestWithTimestamp(
        HttpRequestMessage request, string accessKeyId, string secretAccessKey,
        DateTime timestamp, byte[]? body = null, string? contentSha256 = null)
    {
        var payloadHash = contentSha256 ?? (body is { Length: > 0 }
            ? ToHex(SHA256.HashData(body))
            : "UNSIGNED-PAYLOAD");

        var date = timestamp.ToString("yyyyMMdd");
        var amzDate = timestamp.ToString("yyyyMMdd'T'HHmmss'Z'");
        var uri = request.RequestUri!;
        var host = request.Headers.Host
            ?? (uri.IsAbsoluteUri ? uri.Authority : "localhost:9000");

        // Ensure Host header is set on the request itself (not just DefaultRequestHeaders)
        request.Headers.Host ??= host;

        request.Headers.Remove("x-amz-date");
        request.Headers.Remove("x-amz-content-sha256");
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);

        var amzHeaders = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .Where(h => h.Key.StartsWith("x-amz-", StringComparison.OrdinalIgnoreCase))
            .Select(h => (Name: h.Key.ToLowerInvariant(), Value: string.Join(",", h.Value.Select(v => v.Trim()))))
            .OrderBy(h => h.Name, StringComparer.Ordinal)
            .ToList();
        var signedHeaders = string.Join(";", amzHeaders.Select(h => h.Name).Prepend("host"));

        // Handle both absolute and relative URIs (TestServer uses relative)
        string rawPath;
        string rawQuery;
        if (uri.IsAbsoluteUri)
        {
            rawPath = uri.AbsolutePath;
            rawQuery = uri.Query;
        }
        else
        {
            var raw = uri.OriginalString;
            var qIdx = raw.IndexOf('?');
            rawPath = qIdx < 0 ? raw : raw[..qIdx];
            rawQuery = qIdx < 0 ? "" : raw[(qIdx + 1)..];
        }

        // Normalize canonical URI: decode then re-encode each segment
        // (matches server-side SigV4Signer.GetCanonicalUri behavior)
        var canonicalUri = string.Join("/", rawPath.Split('/').Select(segment => UriEncode(Uri.UnescapeDataString(segment))));
        var canonicalQuery = BuildCanonicalQueryString(rawQuery);

        var canonicalHeaders = $"host:{host}\n" + string.Concat(amzHeaders.Select(h => $"{h.Name}:{h.Value}\n"));

        var canonicalRequest = string.Join("\n",
            request.Method.Method.ToUpperInvariant(),
            canonicalUri,
            canonicalQuery,
            canonicalHeaders,
            signedHeaders,
            payloadHash);

        var scope = $"{date}/{Region}/{Service}/aws4_request";
        var stringToSign = string.Join("\n",
            "AWS4-HMAC-SHA256",
            amzDate,
            scope,
            ToHex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

        var signingKey = DeriveSigningKey(secretAccessKey, date);
        var signature = ToHex(HmacSha256(signingKey, Encoding.UTF8.GetBytes(stringToSign)));

        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "AWS4-HMAC-SHA256",
            $"Credential={accessKeyId}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
    }

    /// <summary>Signs a base64 policy document for POST Object, which authenticates via form fields instead of headers.</summary>
    public static (string Credential, string Signature) SignPolicy(string accessKeyId, string secretAccessKey, string policyBase64)
    {
        var date = DateTime.UtcNow.ToString("yyyyMMdd");
        var signature = ToHex(HmacSha256(DeriveSigningKey(secretAccessKey, date), Encoding.UTF8.GetBytes(policyBase64)));
        return ($"{accessKeyId}/{date}/{Region}/{Service}/aws4_request", signature);
    }

    private static string BuildCanonicalQueryString(string query)
    {
        query = query.TrimStart('?');
        if (string.IsNullOrEmpty(query)) return "";

        var pairs = query.Split('&')
            .Select(p =>
            {
                var eq = p.IndexOf('=');
                return eq < 0
                    ? (Key: UriEncode(Uri.UnescapeDataString(p)), Value: "")
                    : (Key: UriEncode(Uri.UnescapeDataString(p[..eq])),
                       Value: UriEncode(Uri.UnescapeDataString(p[(eq + 1)..])));
            })
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .ThenBy(p => p.Value, StringComparer.Ordinal);

        return string.Join("&", pairs.Select(p => $"{p.Key}={p.Value}"));
    }

    private static byte[] DeriveSigningKey(string secret, string date)
    {
        var kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secret), Encoding.UTF8.GetBytes(date));
        var kRegion = HmacSha256(kDate, Encoding.UTF8.GetBytes(Region));
        var kService = HmacSha256(kRegion, Encoding.UTF8.GetBytes(Service));
        return HmacSha256(kService, Encoding.UTF8.GetBytes("aws4_request"));
    }

    private static byte[] HmacSha256(byte[] key, byte[] data)
    {
        using var mac = new HMACSHA256(key);
        return mac.ComputeHash(data);
    }

    private static string ToHex(byte[] bytes) =>
        Convert.ToHexString(bytes).ToLowerInvariant();

    // The BCL encoder, not a copy of the server's: it leaves exactly the RFC 3986 unreserved characters and encodes per code point.
    private static string UriEncode(string value) => Uri.EscapeDataString(value);
}
