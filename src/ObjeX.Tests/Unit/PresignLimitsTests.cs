using ObjeX.Web.Helpers;

namespace ObjeX.Tests.Unit;

public class PresignLimitsTests
{
    [Theory]
    [InlineData(3600, 604800, null)]
    [InlineData(3600, 604801, "The maximum expiry cannot exceed 7 days, the S3 limit.")]
    [InlineData(7200, 3600, "Default expiry must not exceed the maximum expiry.")]
    public void Error_KeepsTheMaximumWithinTheS3Limit(int defaultSeconds, int maxSeconds, string? error) =>
        Assert.Equal(error, PresignLimits.Error(defaultSeconds, maxSeconds));

    [Theory]
    [InlineData(604800, "7 days")]
    [InlineData(86400, "1 day")]
    [InlineData(43200, "12 hours")]
    [InlineData(5400, "90 minutes")]
    [InlineData(45, "45 seconds")]
    public void Duration_UsesTheLargestWholeUnit(int seconds, string text) =>
        Assert.Equal(text, PresignLimits.Duration(seconds));
}
