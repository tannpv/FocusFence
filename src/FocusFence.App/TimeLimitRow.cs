using System;
using System.Linq;
using System.Windows.Media;
using FocusFence.Core;

namespace FocusFence.App;

public sealed record TimeLimitRow(
    AppTimeLimit Limit,
    string UsageSummary,
    string StatusText,
    Brush StatusColor,
    string ToggleText,
    double RemainingPercent,
    Brush BarColor)
{
    public static TimeLimitRow Create(AppTimeLimit limit, TimeLimitStatus? status)
    {
        var totalSec = status?.TotalAllowedSeconds ?? limit.DailyMinutes * 60;
        var usedSec = status?.UsedSeconds ?? 0;
        var remSec = status?.RemainingSeconds ?? totalSec;
        var remPercent = totalSec > 0 ? Math.Clamp(remSec * 100.0 / totalSec, 0, 100) : 0;
        var summary = $"{FormatDuration(usedSec)} used of {totalSec / 60}m allowance • {FormatDuration(remSec)} left today";
        var isBlocked = status?.IsExhausted == true;
        var statusText = !limit.Enabled ? "Disabled" : isBlocked ? "Limit reached (Blocked)" : "Active";
        var statusColor = !limit.Enabled ? Brushes.Gray : isBlocked ? Brushes.Firebrick : Brushes.SeaGreen;
        var barColor = !limit.Enabled ? Brushes.Silver
            : isBlocked || remSec <= Defaults.LimitWarningMinutes.Min() * 60 ? Brushes.Firebrick
            : remSec <= Defaults.LimitWarningMinutes.Max() * 60 ? Brushes.DarkOrange
            : Brushes.SeaGreen;
        return new(limit, summary, statusText, statusColor, limit.Enabled ? "Disable" : "Enable", remPercent, barColor);
    }

    private static string FormatDuration(int seconds) => seconds is > 0 and < 60 ? $"{seconds}s" : $"{seconds / 60}m";
}
