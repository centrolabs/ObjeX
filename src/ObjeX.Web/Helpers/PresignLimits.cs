using ObjeX.Core.Utilities;

namespace ObjeX.Web.Helpers;

public static class PresignLimits
{
    public static string? Error(int defaultSeconds, int maxSeconds) =>
        maxSeconds > S3Conventions.MaxPresignExpirySeconds ? "The maximum expiry cannot exceed 7 days, the S3 limit."
        : defaultSeconds > maxSeconds ? "Default expiry must not exceed the maximum expiry."
        : null;

    public static string Duration(int seconds)
    {
        var (value, unit) = seconds % 86400 == 0 ? (seconds / 86400, "day")
            : seconds % 3600 == 0 ? (seconds / 3600, "hour")
            : seconds % 60 == 0 ? (seconds / 60, "minute")
            : (seconds, "second");
        return $"{value} {unit}{(value == 1 ? "" : "s")}";
    }
}
