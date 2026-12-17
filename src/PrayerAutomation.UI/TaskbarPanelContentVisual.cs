using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Image = System.Windows.Controls.Image;
using FontFamily = System.Windows.Media.FontFamily;

namespace PrayerAutomation.UI;

/// <summary>Shared WPF content visual used by embedded and overlay taskbar renderers.</summary>
internal sealed class TaskbarPanelContentVisual
{
    private readonly Action _openDetail;
    private readonly Border _root;
    private readonly Image _icon;
    private readonly TextBlock _prayer;
    private readonly TextBlock _countdown;
    private readonly Grid _grid;
    private TaskbarPanelContent _content = TaskbarPanelContent.Unavailable;
    private bool _vertical, _compact, _layoutConfigured;
    private bool _active = true;

    /// <summary>Gets the root border that hosts the panel visual.</summary>
    internal Border Root => _root;

    /// <summary>Initializes the visual with the shared taskbar appearance and click behavior.</summary>
    /// <param name="openDetail">Callback to open the Detail dashboard.</param>
    internal TaskbarPanelContentVisual(Action openDetail)
    {
        _openDetail = openDetail;
        _icon = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        _prayer = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        _countdown = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 16, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
        var grid = _grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRowSpan(_icon, 2);
        Grid.SetColumn(_prayer, 1);
        Grid.SetColumn(_countdown, 1);
        Grid.SetRow(_countdown, 1);
        grid.Children.Add(_icon);
        grid.Children.Add(_prayer);
        grid.Children.Add(_countdown);
        _root = new Border { Child = grid, Padding = new Thickness(5, 2, 5, 2), BorderThickness = new Thickness(1),
            SnapsToDevicePixels = true, ToolTip = "Klik untuk membuka jadwal Detail " + AppBranding.DisplayName };
        _root.MouseLeftButtonUp += (_, e) => { if (_active) _openDetail(); e.Handled = true; };
        AutomationProperties.SetAutomationId(_root, "EmbeddedTaskbarMinimalist");
        AutomationProperties.SetAutomationId(_prayer, "EmbeddedTaskbarNextPrayer");
        AutomationProperties.SetAutomationId(_countdown, "EmbeddedTaskbarCountdown");
    }

    /// <summary>Applies shared countdown content to the visual.</summary>
    /// <param name="content">Shared countdown content.</param>
    internal void ApplyContent(TaskbarPanelContent content)
    {
        if (!_active) return;
        _content = content;
        ThemePalette palette = ThemeManager.Current;
        _root.Background = ThemeManager.ToBrush(palette.WidgetBackground);
        _root.BorderBrush = ThemeManager.ToBrush(palette.Border);
        _root.CornerRadius = new CornerRadius(Math.Max(0, palette.CornerRadius));
        _prayer.Foreground = ThemeManager.ToBrush(palette.WidgetText);
        _countdown.Foreground = ThemeManager.ToBrush(palette.WidgetText);
        if (!content.IsAvailable)
        {
            _prayer.Text = "Jadwal belum tersedia";
            _countdown.Text = "--:--:--";
            _countdown.Foreground = ThemeManager.ToBrush(palette.ErrorText);
            _icon.Source = null;
            AutomationProperties.SetName(_icon, "Jadwal sholat belum tersedia");
            AutomationProperties.SetName(_root, $"{_prayer.Text}, {_countdown.Text}; buka jadwal Detail");
            return;
        }
        _prayer.Text = $"{content.PrayerLabel} · {content.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        string remaining = PrayerUiLogic.FormatCountdown(content.Remaining);
        int separator = remaining.LastIndexOf(':');
        _countdown.Text = _vertical && separator > 0
            ? remaining[..separator] + "\n" + remaining[(separator + 1)..] + "s" : remaining;
        _icon.Source = PrayerWidgetIcons.Create(content.IconKey, _prayer.Foreground);
        AutomationProperties.SetName(_icon, content.AccessibleDescription);
        AutomationProperties.SetName(_root, $"{_prayer.Text}, {_countdown.Text}; buka jadwal Detail");
    }

    /// <summary>Reconfigures the grid for vertical/horizontal and compact/full layouts.</summary>
    /// <param name="vertical">Vertical taskbar orientation.</param>
    /// <param name="compact">Compact rendering mode.</param>
    internal void ConfigureLayout(bool vertical, bool compact)
    {
        bool changed = _vertical != vertical || _compact != compact;
        if (_layoutConfigured && !changed) return;
        _layoutConfigured = true;
        _vertical = vertical;
        _compact = compact;
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = vertical ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        if (!vertical) _grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int row = 0; row < (vertical ? 3 : 2); row++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(_icon, 0); Grid.SetRow(_icon, 0); Grid.SetRowSpan(_icon, vertical ? 1 : 2);
        Grid.SetColumn(_prayer, vertical ? 0 : 1); Grid.SetRow(_prayer, vertical ? 1 : 0);
        Grid.SetColumn(_countdown, vertical ? 0 : 1); Grid.SetRow(_countdown, vertical ? 2 : 1);
        _prayer.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        _prayer.FontSize = vertical ? 9 : 11;
        _prayer.TextAlignment = _countdown.TextAlignment = TextAlignment.Center;
        _icon.Width = _icon.Height = compact ? 18 : 24;
        _icon.Margin = vertical ? new Thickness(0, 0, 0, 3) : new Thickness(0, 0, 7, 0);
        _countdown.FontSize = vertical ? compact ? 8 : 10 : compact ? 13 : 16;
        _root.Padding = vertical ? new Thickness(3, 2, 3, 2) : new Thickness(5, 2, 5, 2);
        if (changed) ApplyContent(_content);
    }

    /// <summary>Sizes and lays out the root visual for the verified panel slot.</summary>
    /// <param name="size">Panel size in device-independent units.</param>
    internal void Arrange(Size size)
    {
        _root.Width = size.Width;
        _root.Height = size.Height;
        _root.Measure(size);
        _root.Arrange(new Rect(size));
        _root.UpdateLayout();
    }

    /// <summary>Stops click handling after the owning renderer is disposed.</summary>
    internal void Detach() => _active = false;
}
