using ObjeX.Web.Components.Ui;
using Radzen;

namespace ObjeX.Tests.Unit;

public class ToastTimingTests
{
    // Radzen's default of 3 s is too short to read; an error stays longest. A longer requested duration wins.
    [Theory]
    [InlineData(NotificationSeverity.Success, 3000, 5000)]
    [InlineData(NotificationSeverity.Info, 3000, 5000)]
    [InlineData(NotificationSeverity.Warning, 3000, 7000)]
    [InlineData(NotificationSeverity.Error, 3000, 10000)]
    [InlineData(NotificationSeverity.Success, 20000, 20000)]
    public void Duration_HasASeverityMinimum(NotificationSeverity severity, double requested, int expected) =>
        Assert.Equal(expected, ToastTiming.DurationMs(severity, requested));
}
