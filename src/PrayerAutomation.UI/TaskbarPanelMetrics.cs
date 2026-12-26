namespace PrayerAutomation.UI;

/// <summary>Content sizes and spacing for one taskbar panel layout, in DIP.</summary>
internal readonly record struct TaskbarPanelMetrics(
    double IconSize,
    double PrayerFontSize,
    double CountdownFontSize,
    double PaddingHorizontal,
    double PaddingVertical,
    double IconMargin)
{
    /// <summary>Returns the content metrics for the requested panel orientation and density.</summary>
    /// <param name="vertical">Vertical taskbar orientation.</param>
    /// <param name="compact">Compact rendering mode.</param>
    /// <param name="mini">Mini one-line/stacked mode for small native taskbars.</param>
    /// <returns>The content metrics in DIP.</returns>
    internal static TaskbarPanelMetrics For(bool vertical, bool compact, bool mini = false)
    {
        if (mini)
            return vertical
                ? new(12, 6, 8, 1, 1, 1)
                : new(14, 8, 10, 3, 1, 2);
        if (vertical)
            return compact
                ? new(16, 8, 8, 2, 2, 2)
                : new(36, 12, 10, 1, 2, 3);
        return compact
            ? new(24, 11, 16, 1.5, 1, 3)
            : new(24, 11, 16, 5, 2, 7);
    }

    /// <summary>Scales the content down while keeping a readable floor and room inside the border.</summary>
    /// <param name="factor">Scale factor at most 1.</param>
    /// <returns>The scaled metrics in DIP.</returns>
    internal TaskbarPanelMetrics Scale(double factor) => new(
        Math.Max(8, IconSize * factor),
        Math.Max(6, PrayerFontSize * factor),
        Math.Max(6, CountdownFontSize * factor),
        Math.Max(1, PaddingHorizontal * factor),
        Math.Max(1, PaddingVertical * factor),
        Math.Max(1, IconMargin * factor));
}

/// <summary>Measured natural size of rendered text, in DIP.</summary>
/// <param name="Width">Width of the widest line.</param>
/// <param name="Height">Height of all lines.</param>
internal readonly record struct TaskbarTextSize(double Width, double Height);

/// <summary>Selects panel metrics that fit inside a slot without crossing the panel border.</summary>
internal static class TaskbarPanelFit
{
    /// <summary>Panel border thickness on every side, in DIP.</summary>
    internal const double BorderThickness = 1;
    private const double MinScale = 0.5;
    private const double ScaleStep = 0.05;

    /// <summary>Fits the base metrics into the available slot using measured text sizes.</summary>
    /// <param name="vertical">Vertical taskbar orientation.</param>
    /// <param name="compact">Compact rendering mode.</param>
    /// <param name="width">Slot width in DIP.</param>
    /// <param name="height">Slot height in DIP.</param>
    /// <param name="prayerVisible">Whether the prayer label is shown.</param>
    /// <param name="allowPrayerEllipsis">Whether a long prayer string may be trimmed instead of forcing a smaller font.</param>
    /// <param name="measurePrayer">Measures the prayer label at one font size.</param>
    /// <param name="measureCountdown">Measures the countdown at one font size.</param>
    /// <param name="mini">Use the mini metrics for small native taskbars.</param>
    /// <returns>The largest scaled metrics that fit the slot.</returns>
    internal static TaskbarPanelMetrics Fit(bool vertical, bool compact, double width, double height,
        bool prayerVisible, bool allowPrayerEllipsis,
        Func<double, TaskbarTextSize> measurePrayer,
        Func<double, TaskbarTextSize> measureCountdown, bool mini = false)
    {
        TaskbarPanelMetrics baseMetrics = TaskbarPanelMetrics.For(vertical, compact, mini);
        if (!(width > 0) || !(height > 0) || !double.IsFinite(width) || !double.IsFinite(height))
            return baseMetrics;
        TaskbarPanelMetrics fallback = baseMetrics.Scale(MinScale);
        for (double scale = 1.0; scale >= MinScale - 1e-9; scale -= ScaleStep)
        {
            TaskbarPanelMetrics metrics = baseMetrics.Scale(scale);
            double innerWidth = width - 2 * BorderThickness - 2 * metrics.PaddingHorizontal;
            double innerHeight = height - 2 * BorderThickness - 2 * metrics.PaddingVertical;
            if (innerWidth <= 0 || innerHeight <= 0) continue;
            TaskbarTextSize prayer = prayerVisible ? measurePrayer(metrics.PrayerFontSize) : default;
            TaskbarTextSize countdown = measureCountdown(metrics.CountdownFontSize);
            double prayerWidth = allowPrayerEllipsis ? Math.Min(prayer.Width, innerWidth) : prayer.Width;
            double requiredWidth, requiredHeight;
            if (vertical)
            {
                requiredWidth = Math.Max(metrics.IconSize, Math.Max(prayerWidth, countdown.Width));
                requiredHeight = metrics.IconSize + metrics.IconMargin +
                    (prayerVisible ? prayer.Height : 0) + countdown.Height;
            }
            else
            {
                requiredWidth = metrics.IconSize + metrics.IconMargin +
                    Math.Max(countdown.Width, prayerVisible ? prayerWidth : 0);
                requiredHeight = Math.Max(metrics.IconSize,
                    countdown.Height + (prayerVisible ? prayer.Height : 0));
            }
            if (requiredWidth <= innerWidth + 1e-6 && requiredHeight <= innerHeight + 1e-6)
                return metrics;
        }
        return fallback;
    }
}
