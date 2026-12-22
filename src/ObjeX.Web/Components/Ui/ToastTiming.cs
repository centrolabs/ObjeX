using Radzen;

namespace ObjeX.Web.Components.Ui;

public static class ToastTiming
{
    // Radzen's 3 s default is too short to read; an error stays longest. A longer requested duration wins.
    public static int DurationMs(NotificationSeverity severity, double? requested) => (int)Math.Max(requested ?? 0, severity switch
    {
        NotificationSeverity.Error => 10000,
        NotificationSeverity.Warning => 7000,
        _ => 5000,
    });
}
