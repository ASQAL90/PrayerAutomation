using System.Windows;
using System.Windows.Media;

namespace PrayerAutomation.UI;

/// <summary>Clips a custom-chrome window to the corner shape of the active theme.</summary>
internal static class ThemeWindowChrome
{
    /// <summary>Attached property; set true on a Window to round its outer shape from WindowCornerRadius.</summary>
    internal static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ThemeWindowChrome), new PropertyMetadata(false, OnEnabledChanged));

    /// <summary>Gets the attached Enabled value of a target element.</summary>
    /// <param name="target">The dependency object to read.</param>
    /// <returns>True when the window opted into themed corner clipping.</returns>
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);

    /// <summary>Sets the attached Enabled value of a target element.</summary>
    /// <param name="target">The dependency object to update.</param>
    /// <param name="value">True to opt in.</param>
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    /// <summary>Attaches or detaches layout listeners when the attached property changes.</summary>
    /// <param name="target">The dependency object whose attached value changed.</param>
    /// <param name="e">Change event arguments.</param>
    private static void OnEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not Window window) return;
        window.Loaded -= OnLoaded;
        window.SizeChanged -= OnSizeChanged;
        window.Closed -= OnClosed;
        if (e.NewValue is not true)
        {
            window.Clip = null;
            return;
        }
        window.Loaded += OnLoaded;
        window.SizeChanged += OnSizeChanged;
        window.Closed += OnClosed;
        if (window.IsLoaded) Refresh(window);
    }

    /// <summary>Applies the clip when the window finishes loading.</summary>
    /// <param name="sender">The loaded window.</param>
    /// <param name="e">Routed event arguments.</param>
    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Window window) Refresh(window);
    }

    /// <summary>Rebuilds the clip after a layout or SizeToContent resize.</summary>
    /// <param name="sender">The resized window.</param>
    /// <param name="e">Size change arguments.</param>
    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Window window) Refresh(window);
    }

    /// <summary>Releases the window clip when the window closes.</summary>
    /// <param name="sender">The closing window.</param>
    /// <param name="e">Event arguments.</param>
    private static void OnClosed(object? sender, EventArgs e)
    {
        if (sender is Window window) window.Clip = null;
    }

    /// <summary>Refreshes clips on all open windows after the active theme changes.</summary>
    /// <param name="application">Application whose windows should be refreshed.</param>
    internal static void RefreshAll(Application application)
    {
        foreach (Window window in application.Windows)
        {
            if (GetEnabled(window)) Refresh(window);
        }
    }

    /// <summary>Updates a window's clip geometry from the current WindowCornerRadius resource.</summary>
    /// <param name="window">The window to shape.</param>
    internal static void Refresh(Window window)
    {
        object? value = window.TryFindResource("WindowCornerRadius");
        CornerRadius radius = value is CornerRadius corners ? corners : default;
        double width = window.ActualWidth;
        double height = window.ActualHeight;
        if (width <= 0 || height <= 0 ||
            (radius.TopLeft <= 0 && radius.TopRight <= 0 && radius.BottomRight <= 0 && radius.BottomLeft <= 0))
        {
            window.Clip = null;
            return;
        }
        window.Clip = BuildGeometry(width, height, radius);
    }

    /// <summary>Builds a per-corner rounded rectangle geometry for a window clip.</summary>
    /// <param name="width">Window width in device-independent pixels.</param>
    /// <param name="height">Window height in device-independent pixels.</param>
    /// <param name="radius">Per-corner radii from the active theme.</param>
    /// <returns>A frozen geometry clipped to the window bounds.</returns>
    private static Geometry BuildGeometry(double width, double height, CornerRadius radius)
    {
        double limit = Math.Min(width, height) / 2;
        double topLeft = Math.Clamp(radius.TopLeft, 0, limit);
        double topRight = Math.Clamp(radius.TopRight, 0, limit);
        double bottomRight = Math.Clamp(radius.BottomRight, 0, limit);
        double bottomLeft = Math.Clamp(radius.BottomLeft, 0, limit);

        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(new Point(topLeft, 0), isFilled: true, isClosed: true);
            context.LineTo(new Point(width - topRight, 0), isStroked: true, isSmoothJoin: false);
            if (topRight > 0)
                context.ArcTo(new Point(width, topRight), new Size(topRight, topRight), 0, false,
                    SweepDirection.Clockwise, true, false);
            context.LineTo(new Point(width, height - bottomRight), true, false);
            if (bottomRight > 0)
                context.ArcTo(new Point(width - bottomRight, height), new Size(bottomRight, bottomRight), 0, false,
                    SweepDirection.Clockwise, true, false);
            context.LineTo(new Point(bottomLeft, height), true, false);
            if (bottomLeft > 0)
                context.ArcTo(new Point(0, height - bottomLeft), new Size(bottomLeft, bottomLeft), 0, false,
                    SweepDirection.Clockwise, true, false);
            context.LineTo(new Point(0, topLeft), true, false);
            if (topLeft > 0)
                context.ArcTo(new Point(topLeft, 0), new Size(topLeft, topLeft), 0, false,
                    SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
