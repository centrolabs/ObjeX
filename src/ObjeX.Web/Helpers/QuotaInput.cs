namespace ObjeX.Web.Helpers;

/// <summary>The quota dialog edits the user's own quota in GB; the global default is never copied into it.</summary>
public static class QuotaInput
{
    private const decimal GiB = 1024m * 1024 * 1024;

    public static decimal Gb(long? ownBytes) => ownBytes is { } bytes ? Math.Round(bytes / GiB, 2) : 0;

    // An unchanged field keeps the stored bytes exactly; 0 clears the own quota, so the default applies again.
    public static long? Bytes(decimal gb, long? ownBytes) =>
        gb == Gb(ownBytes) ? ownBytes : gb <= 0 ? null : (long)(gb * GiB);
}
