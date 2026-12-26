using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace PrayerAutomation.UI;

/// <summary>Enlarged, theme-aware preview of the temporary lock-screen prayer image.</summary>
internal partial class ImagePreviewWindow : Window
{
    /// <summary>Creates the preview window using the active theme's custom chrome and resources.</summary>
    /// <param name="source">Image to display.</param>
    /// <param name="width">Initial window width sized to the work area.</param>
    /// <param name="height">Initial window height sized to the work area.</param>
    internal ImagePreviewWindow(ImageSource source, double width, double height)
    {
        InitializeComponent();
        PreviewImage.Source = source;
        Width = width;
        Height = height;
        string title = LocalizationService.T("Pratinjau gambar layar kunci");
        Title = title;
        HeadingText.Text = title;
        CloseButton.Content = LocalizationService.T("Tutup");
        AutomationProperties.SetName(this, LocalizationService.T("Pratinjau gambar layar kunci diperbesar"));
        AutomationProperties.SetName(CloseButton, LocalizationService.T("Tutup jendela"));
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}
