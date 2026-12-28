using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Image = System.Windows.Controls.Image;
using FontFamily = System.Windows.Media.FontFamily;

namespace PrayerAutomation.UI;

/// <summary>Shared WPF content visual used by embedded and overlay taskbar renderers.</summary>
internal sealed class TaskbarPanelContentVisual
{
    private static readonly Brush HitTestSafeTransparentBrush = CreateHitTestSafeTransparentBrush();
    private readonly Action _openDetail;
    private readonly Border _root;
    private readonly Image _icon;
    private readonly TextBlock _prayer;
    private readonly TextBlock _countdown;
    private readonly Grid _grid;
    private readonly TaskbarPanelVisualState _state = new();
    private TaskbarPanelContent _content = TaskbarPanelContent.Unavailable;
    private bool _vertical, _compact, _mini, _layoutConfigured;
    private bool _active = true;
    private Size _slotSize;
    private string _themeId = string.Empty;
    private string _textMode = WidgetTextColorLogic.ModeAuto;
    private string _textColor = string.Empty;
    private string _backgroundMode = WidgetTextColorLogic.BackgroundModeTheme;
    private string _backgroundCustomColor = string.Empty;
    private string _appearanceKey = string.Empty;
    private string _iconColorKey = string.Empty;
    private Color _sampledBackdrop;
    private bool _hasSampledBackdrop;
    private bool _contrastRefreshPending;
    private readonly DispatcherTimer _contrastTimer;
    private int _opacityPercent = WidgetSettingsLogic.MaximumOpacityPercent;
    private bool _backdropActive;
    private bool _dwmRoundedGlass;
    private Brush? _backgroundBrush, _borderBrush, _textBrush, _errorBrush;
    private string _iconKey = string.Empty, _iconThemeId = string.Empty;
    private ImageSource? _cachedIcon;
    private bool _hasAppliedMetrics;
    private TaskbarPanelMetrics _appliedMetrics;
    private (bool Vertical, bool Compact, bool Mini, double Width, double Height, bool PrayerVisible,
        bool Unavailable, string PrayerText, string CountdownText)? _metricsKey;

    /// <summary>Gets the root border that hosts the panel visual.</summary>
    internal Border Root => _root;

    /// <summary>Gets the configured panel background opacity percentage.</summary>
    internal int OpacityPercent => _opacityPercent;

    /// <summary>Gets the effective background tint color used by the panel and its Acrylic backdrop.</summary>
    internal Color BackgroundTintColor => WidgetTextColorLogic.ResolveBackgroundColor(
        _backgroundMode, _backgroundCustomColor, ThemeManager.Current.WidgetBackground);

    /// <summary>Switches the panel background between transparent Acrylic and the plain translucent fallback.</summary>
    /// <param name="active">True when the host window has an accepted Acrylic backdrop.</param>
    /// <param name="dwmRoundedGlass">True when DWM clips the Acrylic to a rounded top-level window.</param>
    internal void SetBackdropActive(bool active, bool dwmRoundedGlass = false)
    {
        bool rounded = active && dwmRoundedGlass;
        if (_backdropActive == active && _dwmRoundedGlass == rounded) return;
        _backdropActive = active;
        _dwmRoundedGlass = rounded;
        ApplyTheme(ThemeManager.Current, force: true);
    }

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
        _contrastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _contrastTimer.Tick += (_, _) => RefreshAutoContrast();
        AutomationProperties.SetAutomationId(_root, "EmbeddedTaskbarMinimalist");
        AutomationProperties.SetAutomationId(_prayer, "EmbeddedTaskbarNextPrayer");
        AutomationProperties.SetAutomationId(_countdown, "EmbeddedTaskbarCountdown");
    }

    /// <summary>Applies the configured background opacity when it changed.</summary>
    /// <param name="opacityPercent">Background opacity percentage (30..100).</param>
    internal void ApplyOpacity(int opacityPercent)
    {
        int normalized = WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent);
        if (_opacityPercent == normalized) return;
        _opacityPercent = normalized;
        ApplyTheme(ThemeManager.Current, force: true);
    }

    /// <summary>Applies the configured taskbar text color mode without recreating the visual.</summary>
    internal void ApplyTextAppearance(string mode, string? customColor)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        if (_textMode == normalizedMode && _textColor == normalizedColor) return;
        _textMode = normalizedMode;
        _textColor = normalizedColor;
        ApplyTheme(ThemeManager.Current, force: true);
        QueueAutoContrastSample();
    }

    /// <summary>Applies the configured taskbar background mode without recreating the visual.</summary>
    internal void ApplyBackgroundAppearance(string mode, string? customColor)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeBackgroundMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        if (_backgroundMode == normalizedMode && _backgroundCustomColor == normalizedColor) return;
        _backgroundMode = normalizedMode;
        _backgroundCustomColor = normalizedColor;
        ApplyTheme(ThemeManager.Current, force: true);
    }

    private void QueueAutoContrastSample()
    {
        if (_contrastRefreshPending || _textMode != WidgetTextColorLogic.ModeAuto) return;
        _contrastRefreshPending = true;
        _root.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _contrastRefreshPending = false;
            RefreshAutoContrast();
        }));
    }

    private void RefreshAutoContrast()
    {
        if (!_active || _textMode != WidgetTextColorLogic.ModeAuto) return;
        if (!_root.IsVisible || PresentationSource.FromVisual(_root) is not HwndSource source ||
            source.Handle == IntPtr.Zero) return;
        Color sampled = WidgetBackgroundSampler.SampleOrFallback(source.Handle, excludeWindow: false, taskbar: true);
        if (_hasSampledBackdrop && sampled == _sampledBackdrop) return;
        _sampledBackdrop = sampled;
        _hasSampledBackdrop = true;
        ApplyTheme(ThemeManager.Current, force: true);
    }

    /// <summary>Reapplies the active theme palette after a runtime theme change.</summary>
    internal void RefreshTheme()
    {
        ApplyTheme(ThemeManager.Current, force: true);
        QueueAutoContrastSample();
    }

    /// <summary>Applies shared countdown content to the visual when the displayed content changed.</summary>
    /// <param name="content">Shared countdown content.</param>
    internal void ApplyContent(TaskbarPanelContent content)
    {
        if (!_active) return;
        _content = content;
        if (!ApplyContentCore(content)) return;
        ApplyFittedMetricsIfReady(force: false);
    }

    /// <summary>Reconfigures the grid for vertical/horizontal, compact/full, and mini layouts.</summary>
    /// <param name="vertical">Vertical taskbar orientation.</param>
    /// <param name="compact">Compact rendering mode.</param>
    /// <param name="size">Panel slot size in device-independent units.</param>
    /// <param name="mini">Mini one-line/stacked responsive mode for a small taskbar.</param>
    internal void ConfigureLayout(bool vertical, bool compact, Size size, bool mini = false)
    {
        bool layoutChanged = !_layoutConfigured || _vertical != vertical || _compact != compact || _mini != mini;
        if (!_state.ConfigureLayout(vertical, compact, size.Width, size.Height, mini)) return;
        if (layoutChanged)
        {
            _layoutConfigured = true;
            _vertical = vertical;
            _compact = compact;
            _mini = mini;
            _grid.ColumnDefinitions.Clear();
            _grid.RowDefinitions.Clear();
            if (mini)
            {
                if (vertical)
                {
                    _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetColumn(_icon, 0); Grid.SetRow(_icon, 0); Grid.SetRowSpan(_icon, 1);
                    Grid.SetColumn(_countdown, 0); Grid.SetRow(_countdown, 1); Grid.SetRowSpan(_countdown, 1);
                }
                else
                {
                    _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetColumn(_icon, 0); Grid.SetRow(_icon, 0); Grid.SetRowSpan(_icon, 1);
                    Grid.SetColumn(_countdown, 1); Grid.SetRow(_countdown, 0); Grid.SetRowSpan(_countdown, 1);
                }
                _prayer.Visibility = Visibility.Collapsed;
                _countdown.HorizontalAlignment = HorizontalAlignment.Center;
                _countdown.VerticalAlignment = VerticalAlignment.Center;
                _countdown.TextAlignment = TextAlignment.Center;
                _grid.VerticalAlignment = VerticalAlignment.Center;
            }
            else
            {
                _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = vertical ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                if (!vertical) _grid.ColumnDefinitions.Add(new ColumnDefinition());
                for (int row = 0; row < (vertical ? 3 : 2); row++)
                    _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn(_icon, 0); Grid.SetRow(_icon, 0); Grid.SetRowSpan(_icon, vertical ? 1 : 2);
                Grid.SetColumn(_prayer, vertical ? 0 : 1); Grid.SetRow(_prayer, vertical ? 1 : 0); Grid.SetRowSpan(_prayer, 1);
                Grid.SetColumn(_countdown, vertical ? 0 : 1); Grid.SetRow(_countdown, vertical ? 2 : 1); Grid.SetRowSpan(_countdown, 1);
                _prayer.Visibility = TaskbarPanelText.IsPrayerVisible(vertical, compact) ? Visibility.Visible : Visibility.Collapsed;
                _prayer.TextTrimming = TextTrimming.CharacterEllipsis;
                _prayer.TextAlignment = _countdown.TextAlignment = TextAlignment.Center;
                _countdown.HorizontalAlignment = HorizontalAlignment.Stretch;
                _countdown.VerticalAlignment = VerticalAlignment.Center;
                _grid.VerticalAlignment = VerticalAlignment.Center;
            }
        }
        _slotSize = size;
        bool contentApplied = ApplyContentCore(_content);
        ApplyFittedMetricsIfReady(force: !contentApplied);
    }

    private bool ApplyContentCore(TaskbarPanelContent content)
    {
        ThemePalette palette = ThemeManager.Current;
        TaskbarVisualKey key = BuildKey(content, palette);
        if (!_state.NeedsContentApply(key)) return false;
        ApplyTheme(palette);
        _prayer.Text = key.PrayerText;
        _countdown.Text = key.CountdownText;
        ApplyCurrentContentColors();
        AutomationProperties.SetName(_icon, key.IconDescription);
        AutomationProperties.SetName(_root, key.RootDescription);
        return true;
    }

    private TaskbarVisualKey BuildKey(TaskbarPanelContent content, ThemePalette palette)
    {
        if (_mini) return BuildMiniKey(content, palette);
        if (!content.IsAvailable)
        {
            const string unavailablePrayer = "Jadwal belum tersedia";
            const string unavailableCountdown = "--:--:--";
            return new(false, unavailablePrayer, unavailableCountdown, string.Empty,
                "Jadwal sholat belum tersedia",
                $"{unavailablePrayer}, {unavailableCountdown}; buka jadwal Detail", palette.Id);
        }
        string time = content.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        string prayerText = TaskbarPanelText.FormatPrayer(_vertical, content.PrayerLabel, time);
        string remaining = PrayerUiLogic.FormatCountdown(content.Remaining);
        string countdownText = TaskbarPanelText.FormatCountdown(_vertical, _compact, remaining);
        return new(true, prayerText, countdownText, content.IconKey, content.AccessibleDescription,
            $"{content.PrayerLabel} · {time}, {remaining}; buka jadwal Detail", palette.Id);
    }

    /// <summary>Builds the mini key: one horizontal line or the stacked vertical HH:/MM:/SS form,
    /// alternating every few seconds between the next prayer clock and the countdown.</summary>
    /// <param name="content">Shared countdown content.</param>
    /// <param name="palette">Active theme palette.</param>
    /// <returns>Normalized visual content for the mini slot.</returns>
    private TaskbarVisualKey BuildMiniKey(TaskbarPanelContent content, ThemePalette palette)
    {
        if (!content.IsAvailable)
        {
            string unavailable = _vertical
                ? $"--\n{TaskbarSmallWidgetLogic.VerticalSeparator}\n--\n{TaskbarSmallWidgetLogic.VerticalSeparator}\n--"
                : "--:--:--";
            return new(false, "Jadwal belum tersedia", unavailable, string.Empty,
                "Jadwal sholat belum tersedia", "Jadwal sholat belum tersedia; buka jadwal Detail", palette.Id);
        }
        string time = TaskbarSmallWidgetLogic.FormatPrayerClock(content.LocalTime);
        string remaining = PrayerUiLogic.FormatCountdown(content.Remaining);
        bool prayerPhase = content.ShowPrayerTime;
        string display = _vertical
            ? TaskbarSmallWidgetLogic.FormatVertical(prayerPhase, time, remaining)
            : TaskbarSmallWidgetLogic.FormatHorizontal(prayerPhase, time, remaining);
        string rootDescription = $"{content.PrayerLabel} · {time}, {remaining}; buka jadwal Detail";
        string accessibleText = prayerPhase
            ? $"{content.PrayerLabel} pukul {time}"
            : $"{content.PrayerLabel} sisa {remaining}";
        return new(true, accessibleText, display, content.IconKey, content.AccessibleDescription,
            rootDescription, palette.Id);
    }

    private void ApplyTheme(ThemePalette palette, bool force = false)
    {
        Color tint = BackgroundTintColor;
        Color backdrop = _hasSampledBackdrop
            ? _sampledBackdrop
            : WidgetTextColorLogic.FallbackBackdropColor(true, WidgetBackgroundSampler.IsSystemDarkTheme(true));
        Color effective = WidgetTextColorLogic.EffectiveBackground(tint, backdrop, _opacityPercent, _backdropActive);
        WidgetTextColors colors = WidgetTextColorLogic.Resolve(_textMode, _textColor, effective, palette);
        string appearanceKey = $"{palette.Id}|{_opacityPercent}|{_backdropActive}|{_dwmRoundedGlass}|{_textMode}|{_textColor}|" +
            $"{_backgroundMode}|{_backgroundCustomColor}|{tint.R},{tint.G},{tint.B}|" +
            $"{colors.Primary.R},{colors.Primary.G},{colors.Primary.B}|" +
            $"{colors.Secondary.R},{colors.Secondary.G},{colors.Secondary.B}|" +
            $"{colors.Accent.R},{colors.Accent.G},{colors.Accent.B}";
        if (!force && _appearanceKey == appearanceKey) return;
        _appearanceKey = appearanceKey;
        _themeId = palette.Id;
        _backgroundBrush = FrozenBrush(tint);
        _borderBrush = ThemeManager.ToBrush(palette.Border);
        _textBrush = FrozenBrush(colors.Primary);
        _errorBrush = ThemeManager.ToBrush(palette.ErrorText);
        _iconColorKey = $"{palette.Id}|{colors.Primary.R},{colors.Primary.G},{colors.Primary.B}";
        _root.Background = _backdropActive ? HitTestSafeTransparentBrush : FadeBackground(_backgroundBrush);
        _root.BorderBrush = _borderBrush;
        _root.CornerRadius = new CornerRadius(
            WidgetGlassLogic.EffectiveCornerRadiusDip(palette.CornerRadius, _dwmRoundedGlass));
        ApplyCurrentContentColors();
    }

    private static Brush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Builds a visually transparent brush whose non-zero alpha still receives hits on the layered popup.</summary>
    private static Brush CreateHitTestSafeTransparentBrush() => FrozenBrush(Color.FromArgb(1, 0, 0, 0));

    private void ApplyCurrentContentColors()
    {
        bool available = _content.IsAvailable;
        _prayer.Foreground = _textBrush;
        _countdown.Foreground = available ? _textBrush : _errorBrush;
        if (available && !string.IsNullOrEmpty(_content.IconKey))
            _icon.Source = GetIcon(_content.IconKey, _textBrush!);
        else
            _icon.Source = null;
    }

    /// <summary>Applies the configured background opacity to a theme brush.</summary>
    /// <param name="brush">Base background brush.</param>
    /// <returns>The brush with the effective opacity.</returns>
    private Brush FadeBackground(Brush brush)
    {
        if (_opacityPercent >= WidgetSettingsLogic.MaximumOpacityPercent) return brush;
        return WithOpacity(brush, WidgetSettingsLogic.OpacityFromPercent(_opacityPercent));
    }

    private static Brush WithOpacity(Brush brush, double opacity)
    {
        double clamped = double.IsFinite(opacity) ? Math.Clamp(opacity, 0d, 1d) : 0d;
        if (clamped >= 1d) return brush;
        if (brush is SolidColorBrush solid)
        {
            var faded = new SolidColorBrush(solid.Color) { Opacity = clamped };
            faded.Freeze();
            return faded;
        }
        Brush clone = brush.Clone();
        clone.Opacity = clamped;
        if (clone.CanFreeze) clone.Freeze();
        return clone;
    }

    private ImageSource? GetIcon(string key, Brush foreground)
    {
        if (_cachedIcon is not null && _iconKey == key && _iconThemeId == _iconColorKey) return _cachedIcon;
        _cachedIcon = PrayerWidgetIcons.Create(key, foreground);
        _iconKey = key;
        _iconThemeId = _iconColorKey;
        return _cachedIcon;
    }

    private void ApplyFittedMetricsIfReady(bool force)
    {
        if (!_layoutConfigured || _slotSize.Width <= 0 || _slotSize.Height <= 0) return;
        bool prayerVisible = _prayer.Visibility == Visibility.Visible;
        var key = (_vertical, _compact, _mini, _slotSize.Width, _slotSize.Height, prayerVisible,
            Unavailable: !_content.IsAvailable, PrayerText: _prayer.Text, CountdownText: _countdown.Text);
        if (!force && _metricsKey is { } previous && previous == key) return;
        _metricsKey = key;
        TaskbarPanelMetrics metrics = TaskbarPanelFit.Fit(_vertical, _compact, _slotSize.Width, _slotSize.Height,
            prayerVisible, !_mini && !_content.IsAvailable,
            fontSize => MeasureText(_prayer, fontSize),
            fontSize => MeasureText(_countdown, fontSize), _mini);
        if (_hasAppliedMetrics && _appliedMetrics == metrics)
        {
            // MeasureText left the trial font size on the blocks; restore the applied size
            // without invalidating layout again.
            if (_prayer.FontSize != metrics.PrayerFontSize) _prayer.FontSize = metrics.PrayerFontSize;
            if (_countdown.FontSize != metrics.CountdownFontSize) _countdown.FontSize = metrics.CountdownFontSize;
            return;
        }
        _hasAppliedMetrics = true;
        _appliedMetrics = metrics;
        ApplyMetrics(metrics);
    }

    private static TaskbarTextSize MeasureText(TextBlock block, double fontSize)
    {
        block.FontSize = fontSize;
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size desired = block.DesiredSize;
        return new(desired.Width, desired.Height);
    }

    private void ApplyMetrics(TaskbarPanelMetrics metrics)
    {
        _prayer.FontSize = metrics.PrayerFontSize;
        _countdown.FontSize = metrics.CountdownFontSize;
        _icon.Width = _icon.Height = metrics.IconSize;
        _icon.Margin = _vertical ? new Thickness(0, 0, 0, metrics.IconMargin) : new Thickness(0, 0, metrics.IconMargin, 0);
        _root.Padding = new Thickness(metrics.PaddingHorizontal, metrics.PaddingVertical,
            metrics.PaddingHorizontal, metrics.PaddingVertical);
        _prayer.TextTrimming = TextTrimming.CharacterEllipsis;
        _icon.InvalidateMeasure();
        _prayer.InvalidateMeasure();
        _countdown.InvalidateMeasure();
        _grid.InvalidateMeasure();
        _root.InvalidateMeasure();
    }

    /// <summary>Sizes and lays out the root visual for the verified panel slot.</summary>
    /// <param name="size">Panel size in device-independent units.</param>
    internal void Arrange(Size size)
    {
        if (!_state.ShouldArrange(size.Width, size.Height)) return;
        _root.Width = size.Width;
        _root.Height = size.Height;
        _root.Measure(size);
        _root.Arrange(new Rect(size));
        _root.UpdateLayout();
        _contrastTimer.Start();
        QueueAutoContrastSample();
    }

    /// <summary>Stops click handling and background sampling after the owning renderer is disposed.</summary>
    internal void Detach()
    {
        _active = false;
        _contrastTimer.Stop();
    }
}
