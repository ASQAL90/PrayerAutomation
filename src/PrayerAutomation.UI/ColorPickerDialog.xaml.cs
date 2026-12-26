using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace PrayerAutomation.UI;

/// <summary>Visual color picker with preset swatches, brightness control, and contrast preview.</summary>
internal partial class ColorPickerDialog : Window
{
    private static readonly string[] Palette =
    [
        "#FFFFFF", "#F8FAFC", "#E2E8F0", "#CBD5E1", "#94A3B8", "#64748B", "#334155", "#111827",
        "#EF4444", "#F97316", "#F59E0B", "#FACC15", "#84CC16", "#22C55E", "#14B8A6", "#22D3EE",
        "#0EA5E9", "#3B82F6", "#6366F1", "#8B5CF6", "#A855F7", "#D946EF", "#EC4899", "#F43F5E",
        "#FECACA", "#FED7AA", "#FEF08A", "#D9F99D", "#BBF7D0", "#99F6E4", "#BAE6FD", "#DDD6FE"
    ];

    private Color _baseColor = Colors.White;
    private Color _selectedColor = Colors.White;
    private bool _updating = true;
    private readonly bool _forBackground;

    /// <summary>Creates the dialog preselected with the given color.</summary>
    internal ColorPickerDialog(string? initialColor, string titleKey = "Pilih warna teks", bool forBackground = false)
    {
        _forBackground = forBackground;
        if (WidgetTextColorLogic.TryParseColor(initialColor, out Color initial))
        {
            _baseColor = initial;
            _selectedColor = initial;
        }
        InitializeComponent();
        Icon = App.LoadApplicationIcon();
        string title = LocalizationService.T(titleKey);
        Title = $"{AppBranding.DisplayName} - {title}";
        HeadingText.Text = title;
        if (forBackground)
        {
            PreviewLightText.Text = LocalizationService.T("Contoh teks gelap");
            PreviewDarkText.Text = LocalizationService.T("Contoh teks terang");
        }
        BuildSwatches();
        _updating = false;
        BrightnessSlider.Value = 100;
        UpdatePreview();
    }

    /// <summary>Selected normalized #RRGGBB color after the dialog is accepted.</summary>
    internal string SelectedHex { get; private set; } = "#FFFFFF";

    /// <summary>Shows the picker modally and returns the chosen #RRGGBB, or null when cancelled.</summary>
    internal static string? Pick(Window owner, string? initialColor, string titleKey = "Pilih warna teks",
        bool forBackground = false)
    {
        var dialog = new ColorPickerDialog(initialColor, titleKey, forBackground) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.SelectedHex : null;
    }

    private void BuildSwatches()
    {
        foreach (string hex in Palette)
        {
            Color color = WidgetTextColorLogic.FromHex(hex);
            var swatch = new Button
            {
                Tag = hex,
                Width = 34,
                Height = 34,
                Margin = new Thickness(3),
                Padding = new Thickness(0),
                Background = new SolidColorBrush(color),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(3),
                ToolTip = hex
            };
            AutomationProperties.SetAutomationId(swatch, "ColorSwatch_" + hex.TrimStart('#'));
            AutomationProperties.SetName(swatch, hex);
            swatch.Click += Swatch_Click;
            SwatchPanel.Children.Add(swatch);
        }
    }

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string hex } || !WidgetTextColorLogic.TryParseColor(hex, out Color color))
            return;
        _baseColor = color;
        _updating = true;
        BrightnessSlider.Value = 100;
        _updating = false;
        _selectedColor = _baseColor;
        UpdatePreview();
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating) return;
        _selectedColor = WidgetTextColorLogic.ScaleBrightness(_baseColor, e.NewValue / 100.0);
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        _selectedColor = WidgetTextColorLogic.ScaleBrightness(_baseColor,
            _updating ? 1.0 : BrightnessSlider.Value / 100.0);
        string hex = WidgetTextColorLogic.ToHexColor(_selectedColor);
        SelectedHex = hex;
        SelectedColorValue.Text = hex;
        BrightnessValueLabel.Text = _updating
            ? "100%"
            : Math.Round(BrightnessSlider.Value).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
        var brush = new SolidColorBrush(_selectedColor);
        brush.Freeze();
        if (_forBackground)
        {
            PreviewLightBox.Background = brush;
            PreviewDarkBox.Background = brush;
            PreviewLightText.Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
            PreviewDarkText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        }
        else
        {
            PreviewLightBox.Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
            PreviewDarkBox.Background = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
            PreviewLightText.Foreground = brush;
            PreviewDarkText.Foreground = brush;
        }
        bool atFullBrightness = _updating || BrightnessSlider.Value >= 99.5;
        foreach (Button swatch in SwatchPanel.Children.OfType<Button>())
        {
            bool selected = atFullBrightness && string.Equals(swatch.Tag as string, hex, StringComparison.OrdinalIgnoreCase);
            swatch.BorderBrush = selected
                ? (TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue)
                : (TryFindResource("AppBorderBrush") as Brush ?? Brushes.Gray);
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        SelectedHex = WidgetTextColorLogic.ToHexColor(_selectedColor);
        DialogResult = true;
    }

    /// <summary>Cancels the color picker from the themed header close button.</summary>
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>Lets the custom header drag the dialog.</summary>
    private void OnHeaderMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }
}
