using Microsoft.Extensions.Primitives;

namespace ObjeX.Api.S3;

/// <summary>
/// Query subresources ObjeX does not implement. A request carrying one must get 501 instead of falling
/// through to the plain bucket or object handler, which would create, overwrite or delete.
/// </summary>
public static class S3Subresources
{
    private static readonly string[] Bucket =
    [
        "accelerate", "acl", "analytics", "cors", "encryption", "intelligent-tiering", "inventory", "lifecycle",
        "logging", "metrics", "notification", "object-lock", "ownershipControls", "policy", "policyStatus",
        "publicAccessBlock", "replication", "requestPayment", "tagging", "versioning", "website",
    ];

    private static readonly string[] Object =
        ["acl", "attributes", "legal-hold", "restore", "retention", "select", "tagging", "torrent"];

    public static bool IsUnsupportedOnBucket(HttpRequest request) => Bucket.Any(request.Query.ContainsKey);

    public static bool IsUnsupportedOnObject(HttpRequest request, bool allowTagging = false) =>
        Object.Any(q => request.Query.ContainsKey(q) && !(allowTagging && q == "tagging"));

    // No bucket has an Object Lock configuration and no object a customer key; accepting the headers would claim both.
    // Headers, or the form fields of POST Object.
    public static IResult? UnsupportedFields(IEnumerable<KeyValuePair<string, StringValues>> fields)
    {
        var list = fields.ToList();
        if (list.Any(f => f.Key.StartsWith("x-amz-object-lock-", StringComparison.OrdinalIgnoreCase)))
            return S3Xml.Error(S3Errors.InvalidRequest, "Bucket is missing Object Lock Configuration");
        if (list.Any(f => f.Key.Contains("server-side-encryption-customer-", StringComparison.OrdinalIgnoreCase)
                || f.Key.Equals("x-amz-bucket-object-lock-enabled", StringComparison.OrdinalIgnoreCase) && f.Value.ToString().Equals("true", StringComparison.OrdinalIgnoreCase)))
            return NotImplemented();
        return null;
    }

    public static IResult NotImplemented() =>
        S3Xml.Error(S3Errors.NotImplemented, "This operation is not yet supported.", StatusCodes.Status501NotImplemented);
}
