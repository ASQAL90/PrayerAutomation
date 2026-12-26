using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Image = System.Windows.Controls.Image;

namespace PrayerAutomation.UI;

/// <summary>Resolved colors and frame shape used by one settings-overlay widget preview.</summary>
/// <param name="FrameColor">Effective panel background after opacity and backdrop composition.</param>
/// <param name="BorderColor">Outer border color.</param>
/// <param name="Primary">Primary text color.</param>
/// <param name="Secondary">Secondary text color.</param>
/// <param name="Accent">Accent text color.</param>
/// <param name="CornerRadius">Frame corner radius in device-independent pixels.</param>
internal readonly record struct WidgetPreviewAppearance(
    Color FrameColor,
    Color BorderColor,
    Color Primary,
    Color Secondary,
    Color Accent,
    double CornerRadius);

/// <summary>Lightweight static replica of a desktop or taskbar widget used only for live color previews.</summary>
internal sealed class WidgetPreviewVisual : Border
{
    private readonly string _mode;
    private readonly List<TextBlock> _primary = [];
    private readonly List<TextBlock> _secondary = [];
    private readonly List<TextBlock> _accent = [];
    private readonly List<(Image Image, string Key)> _icons = [];
    private Color _iconColor = Colors.Transparent;

    /// <summary>Gets the normalized preview mode token: essential, minimalist, detail, or taskbar.</summary>
    internal string PreviewMode => _mode;

    /// <summary>Gets the fixed preview width.</summary>
    internal double PreferredWidth { get; }

    /// <summary>Gets the fixed preview height.</summary>
    internal double PreferredHeight { get; }

    /// <summary>Builds a preview replica for one widget mode with representative schedule data.</summary>
    internal WidgetPreviewVisual(string mode, IReadOnlyList<PrayerEntry> entries, DateTime now,
        string location, string timeZoneId, string method)
    {
        _mode = string.Equals(mode, "taskbar", StringComparison.OrdinalIgnoreCase)
            ? "taskbar"
            : WidgetSettingsLogic.NormalizeMode(mode);
        IReadOnlyList<PrayerEntry> essential = PrayerUiLogic.EssentialPrayerTimes(entries);
        if (essential.Count == 0)
            essential = entries.OrderBy(entry => entry.Time).Take(5).ToArray();
        (PrayerEntry next, TimeSpan remaining) = NextPrayer(essential, now);
        SnapsToDevicePixels = true;
        BorderThickness = new Thickness(1);

        switch (_mode)
        {
            case "taskbar":
                PreferredWidth = 136;
                PreferredHeight = 44;
                Padding = new Thickness(5, 2, 5, 2);
                Child = BuildTaskbar(next, remaining);
                break;
            case "minimalist":
                PreferredWidth = 470;
                PreferredHeight = 34;
                Padding = new Thickness(9, 2, 9, 2);
                Child = AddHideGlyph(BuildMinimalist(next, remaining), alignTop: false);
                break;
            case "detail":
                PreferredWidth = 440;
                PreferredHeight = 300;
                Padding = new Thickness(8, 8, 8, 2);
                Child = AddHideGlyph(BuildDetail(entries, next, remaining, now, location, timeZoneId, method), alignTop: true);
                break;
            default:
                PreferredWidth = 700;
                PreferredHeight = 34;
                Padding = new Thickness(9, 2, 9, 2);
                Child = AddHideGlyph(BuildEssential(essential), alignTop: false);
                break;
        }
        Width = PreferredWidth;
        Height = PreferredHeight;
        AutomationProperties.SetAutomationId(this, "OverlayPreviewWidget_" + _mode);
    }

    /// <summary>Applies effective colors and frame shape without rebuilding the preview tree.</summary>
    internal void ApplyAppearance(WidgetPreviewAppearance appearance)
    {
        var frame = new SolidColorBrush(appearance.FrameColor);
        frame.Freeze();
        var border = new SolidColorBrush(appearance.BorderColor);
        border.Freeze();
        var primary = new SolidColorBrush(appearance.Primary);
        primary.Freeze();
        var secondary = new SolidColorBrush(appearance.Secondary);
        secondary.Freeze();
        var accent = new SolidColorBrush(appearance.Accent);
        accent.Freeze();
        Background = frame;
        BorderBrush = border;
        CornerRadius = new CornerRadius(Math.Max(0d, appearance.CornerRadius));
        foreach (TextBlock text in _primary) text.Foreground = primary;
        foreach (TextBlock text in _secondary) text.Foreground = secondary;
        foreach (TextBlock text in _accent) text.Foreground = accent;
        if (_iconColor == appearance.Primary) return;
        _iconColor = appearance.Primary;
        foreach ((Image image, string key) in _icons)
            image.Source = PrayerWidgetIcons.Create(key, primary);
    }

    private UIElement AddHideGlyph(UIElement content, bool alignTop)
    {
        var host = new Grid();
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        host.Children.Add(content);
        var glyph = new TextBlock
        {
            Text = "x",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            MinWidth = 24,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = alignTop ? VerticalAlignment.Top : VerticalAlignment.Center,
            Margin = new Thickness(alignTop ? 2 : 6, 0, 0, 0)
        };
        _secondary.Add(glyph);
        Grid.SetColumn(glyph, 1);
        host.Children.Add(glyph);
        return host;
    }

    private UIElement BuildEssential(IReadOnlyList<PrayerEntry> essential)
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        for (int index = 0; index < essential.Count; index++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (index < essential.Count - 1)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        for (int index = 0; index < essential.Count; index++)
        {
            PrayerEntry entry = essential[index];
            var text = new TextBlock
            {
                Text = $"{entry.Label}  {entry.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture)}",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3, 0, 3, 0)
            };
            _primary.Add(text);
            Grid.SetColumn(text, index * 2);
            grid.Children.Add(text);
            if (index >= essential.Count - 1) continue;
            var separator = new Border
            {
                Width = 1,
                Height = 22,
                Background = ThemeManager.ToBrush(ThemeManager.Current.Border),
                Margin = new Thickness(5, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(separator, index * 2 + 1);
            grid.Children.Add(separator);
        }
        return grid;
    }

    private UIElement BuildMinimalist(PrayerEntry next, TimeSpan remaining)
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Image
        {
            Width = 18,
            Height = 18,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _icons.Add((icon, next.Key));
        grid.Children.Add(icon);
        var prayer = new TextBlock
        {
            Text = LocalizationService.Format("Berikutnya: {0} \u2014 {1}", next.Label,
                next.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture)),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        _primary.Add(prayer);
        Grid.SetColumn(prayer, 1);
        grid.Children.Add(prayer);
        var countdown = new TextBlock
        {
            Text = PrayerUiLogic.FormatCountdown(remaining),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(14, 0, 0, 0)
        };
        _accent.Add(countdown);
        Grid.SetColumn(countdown, 2);
        grid.Children.Add(countdown);
        return grid;
    }

    private UIElement BuildDetail(IReadOnlyList<PrayerEntry> entries, PrayerEntry next, TimeSpan remaining,
        DateTime now, string location, string timeZoneId, string method)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var header = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var clock = new TextBlock
        {
            Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            FontSize = 25,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        _primary.Add(clock);
        header.Children.Add(clock);
        var date = new TextBlock
        {
            Text = now.ToString("dddd, d MMM yyyy", LocalizationService.CurrentCulture),
            FontSize = 11,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        _secondary.Add(date);
        Grid.SetColumn(date, 1);
        header.Children.Add(date);
        panel.Children.Add(header);

        var locationText = new TextBlock
        {
            Text = location,
            FontSize = 11,
            Margin = new Thickness(0, 3, 0, 0)
        };
        _secondary.Add(locationText);
        panel.Children.Add(locationText);

        var context = new TextBlock
        {
            Text = $"{timeZoneId} · {method}",
            FontSize = 10,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 5)
        };
        _secondary.Add(context);
        panel.Children.Add(context);

        var countdown = new TextBlock
        {
            Text = LocalizationService.Format("Berikutnya: {0} pukul {1}", next.Label,
                next.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture)) + " \u2014 " +
                PrayerUiLogic.FormatCountdown(remaining),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };
        _accent.Add(countdown);
        panel.Children.Add(countdown);

        var listTitle = new TextBlock
        {
            Text = LocalizationService.T("JADWAL HARI INI"),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 9, 0, 4)
        };
        _secondary.Add(listTitle);
        panel.Children.Add(listTitle);

        foreach (PrayerEntry entry in entries.OrderBy(item => item.Time))
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new Border
            {
                Background = ThemeManager.ToBrush(ThemeCatalog.PrayerColor(ThemeManager.Current, entry.Key)),
                CornerRadius = new CornerRadius(1),
                Margin = new Thickness(0, 2, 7, 2)
            });
            var icon = new Image
            {
                Width = 18,
                Height = 18,
                Margin = new Thickness(6, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _icons.Add((icon, entry.Key));
            Grid.SetColumn(icon, 1);
            row.Children.Add(icon);
            var label = new TextBlock
            {
                Text = entry.Label,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            _primary.Add(label);
            Grid.SetColumn(label, 2);
            row.Children.Add(label);
            var time = new TextBlock
            {
                Text = entry.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _accent.Add(time);
            Grid.SetColumn(time, 3);
            row.Children.Add(time);
            panel.Children.Add(row);
        }
        return panel;
    }

    private UIElement BuildTaskbar(PrayerEntry next, TimeSpan remaining)
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var icon = new Image
        {
            Width = 24,
            Height = 24,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _icons.Add((icon, next.Key));
        Grid.SetRowSpan(icon, 2);
        grid.Children.Add(icon);
        var prayer = new TextBlock
        {
            Text = TaskbarPanelText.FormatPrayer(false, next.Label, next.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture)),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        _primary.Add(prayer);
        Grid.SetColumn(prayer, 1);
        Grid.SetRow(prayer, 0);
        grid.Children.Add(prayer);
        var countdown = new TextBlock
        {
            Text = TaskbarPanelText.FormatCountdown(false, false, PrayerUiLogic.FormatCountdown(remaining)),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _primary.Add(countdown);
        Grid.SetColumn(countdown, 1);
        Grid.SetRow(countdown, 1);
        grid.Children.Add(countdown);
        return grid;
    }

    private static (PrayerEntry Next, TimeSpan Remaining) NextPrayer(IReadOnlyList<PrayerEntry> essential, DateTime now)
    {
        if (essential.Count == 0)
            return (new PrayerEntry("Dhuhr", LocalizationService.T("Dzuhur"), TimeSpan.FromHours(12)), TimeSpan.FromMinutes(9));
        PrayerEntry? today = essential.FirstOrDefault(entry => entry.Time >= now.TimeOfDay);
        PrayerEntry next = today ?? essential[0];
        TimeSpan remaining = next.Time - now.TimeOfDay;
        if (remaining < TimeSpan.Zero) remaining += TimeSpan.FromDays(1);
        return (next, remaining);
    }
}
