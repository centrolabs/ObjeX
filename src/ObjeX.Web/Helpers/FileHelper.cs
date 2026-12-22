using ObjeX.Core.Validation;

namespace ObjeX.Web.Helpers;

public static class FileHelper
{
    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }

    public static string ObjectUrl(string bucket, string key, bool download = false)
    {
        var url = KeyUrl("/api/objects", bucket, key);
        return download ? url + (url.Contains('?') ? "&" : "?") + "download=true" : url;
    }

    public static string UploadUrl(string bucket, string key) => KeyUrl("/api/upload", bucket, key);

    // Browsers resolve "." and ".." segments, also as %2e, before sending; such a key goes in the query instead.
    static string KeyUrl(string root, string bucket, string key) =>
        key.Split('/').Any(s => s is "." or "..")
            ? $"{root}/{Uri.EscapeDataString(bucket)}?key={Uri.EscapeDataString(key)}"
            : $"{root}/{Uri.EscapeDataString(bucket)}/{KeyPath(key)}";

    /// <summary>Keys may contain URL syntax (#, ?, %, &amp;); each segment is encoded, slashes stay so the URL reads like the key.</summary>
    static string KeyPath(string key) => string.Join("/", key.Split('/').Select(Uri.EscapeDataString));

    /// <summary>The folder that holds a key, as a page link. Keys may contain URL syntax, so each segment is encoded while the slashes stay readable.</summary>
    /// <summary>The folder of a key with the key preselected (Objects reads ?select=).</summary>
    public static string ObjectInFolderUrl(string bucket, string key)
    {
        var url = FolderUrl(bucket, key);
        return $"{url}{(url.Contains('?') ? "&" : "?")}select={Uri.EscapeDataString(key)}";
    }

    public static string FolderUrl(string bucket, string key)
    {
        var url = $"/buckets/{Uri.EscapeDataString(bucket)}";
        var cut = key.LastIndexOf('/');
        if (cut < 0) return url;

        var folder = key[..(cut + 1)];
        return $"{url}?prefix={string.Join("/", folder.Split('/').Select(Uri.EscapeDataString))}";
    }

    /// <summary>The last segment of a key, the name the file shows under.</summary>
    public static string Name(string key) => key[(key.LastIndexOf('/') + 1)..];

    /// <summary>Where a key lives: its bucket, then the folders above it.</summary>
    public static string Location(string bucket, string key)
    {
        var cut = key.LastIndexOf('/');
        return cut < 0 ? bucket : $"{bucket}/{key[..cut]}";
    }

    public static string FolderZipUrl(string bucket, string prefix) =>
        $"{ZipUrl(bucket)}?prefix={Uri.EscapeDataString(prefix)}";

    public static string ZipUrl(string bucket) => $"/api/zip/{Uri.EscapeDataString(bucket)}";

    /// <summary>The placeholder key of a new folder under prefix, or why the name cannot be one.</summary>
    public static (string? Key, string? Error) FolderKey(string prefix, string name)
    {
        name = name.Trim().Trim('/');
        if (name.Length == 0) return (null, "Folder name cannot be empty.");
        if (name.Contains('/')) return (null, "Use the UI to nest folders — no slashes allowed here.");
        var key = $"{prefix}{name}/";
        return ObjectKeyValidator.GetValidationError(key) is { } error ? (null, error) : (key, null);
    }
}
