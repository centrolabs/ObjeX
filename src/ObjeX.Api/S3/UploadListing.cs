using ObjeX.Core.Models;

namespace ObjeX.Api.S3;

/// <summary>One page of ListMultipartUploads: key order, then initiation; prefix, delimiter, markers and max-uploads as on AWS.</summary>
public record UploadListing(IReadOnlyList<MultipartUpload> Uploads, IReadOnlyList<string> CommonPrefixes, bool IsTruncated,
    string? NextKeyMarker, string? NextUploadIdMarker, string Prefix, string? Delimiter, string? KeyMarker, string? UploadIdMarker, int MaxUploads)
{
    public static UploadListing Page(IEnumerable<MultipartUpload> all, IQueryCollection query)
    {
        string? Get(string name) => query[name].ToString() is { Length: > 0 } value ? value : null;
        var prefix = Get("prefix") ?? "";
        var delimiter = Get("delimiter");
        var keyMarker = Get("key-marker");
        var idMarker = Get("upload-id-marker");
        var max = int.TryParse(Get("max-uploads"), out var m) ? Math.Clamp(m, 0, 1000) : 1000;

        var ordered = all.Where(u => u.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(u => u.Key, StringComparer.Ordinal).ThenBy(u => u.CreatedAt).ThenBy(u => u.Id).ToList();
        var marker = keyMarker is null || idMarker is null ? -1 : ordered.FindIndex(u => u.Key == keyMarker && u.Id.ToString() == idMarker);
        var start = keyMarker is null ? 0
            : marker >= 0 ? marker + 1
            : ordered.FindIndex(u => string.CompareOrdinal(u.Key, keyMarker) > 0) is var after and >= 0 ? after : ordered.Count;

        var uploads = new List<MultipartUpload>();
        var prefixes = new List<string>();
        string? nextKey = null, nextId = null;
        foreach (var upload in ordered.Skip(start))
        {
            var common = delimiter is null || upload.Key.IndexOf(delimiter, prefix.Length, StringComparison.Ordinal) is not (var idx and >= 0)
                ? null : upload.Key[..(idx + delimiter.Length)];
            // A common prefix at or before the marker was returned on an earlier page.
            if (common is not null && (prefixes.Count > 0 && prefixes[^1] == common || keyMarker is not null && string.CompareOrdinal(common, keyMarker) <= 0))
                continue;
            if (uploads.Count + prefixes.Count == max)
                return new(uploads, prefixes, true, nextKey, nextId, prefix, delimiter, keyMarker, idMarker, max);
            if (common is null)
            {
                uploads.Add(upload);
                (nextKey, nextId) = (upload.Key, upload.Id.ToString());
            }
            else
            {
                prefixes.Add(common);
                (nextKey, nextId) = (common, null);
            }
        }
        return new(uploads, prefixes, false, null, null, prefix, delimiter, keyMarker, idMarker, max);
    }
}
