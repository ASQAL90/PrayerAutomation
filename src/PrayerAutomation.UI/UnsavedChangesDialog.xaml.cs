// Code-behind for the unsaved-changes confirmation dialog.
using System.Windows;

namespace PrayerAutomation.UI;

/// <summary>User's choice in the unsaved-changes dialog.</summary>
internal enum UnsavedChangesChoice { Cancel, Save, Discard }

/// <summary>Confirmation dialog shown when the user closes a window with unsaved changes.</summary>
internal partial class UnsavedChangesDialog : Window
{
    /// <summary>The choice the user made; defaults to Cancel until a button is clicked.</summary>
    internal UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    /// <summary>Initializes the dialog; in discard-only mode the save option is hidden.</summary>
    /// <param name="discardOnly">When true, only discard/cancel options are shown.</param>
    /// <param name="message">Replacement message; tested flows explain their own reason.</param>
    /// <param name="saveLabel">Replacement label for the save action.</param>
    /// <param name="discardLabel">Replacement label for the discard action.</param>
    /// <param name="title">Replacement window title.</param>
    internal UnsavedChangesDialog(bool discardOnly = false, string? message = null,
        string? saveLabel = null, string? discardLabel = null, string? title = null)
    {
        InitializeComponent();
        Icon = App.LoadApplicationIcon();
        if (!string.IsNullOrWhiteSpace(title)) Title = AppBranding.DisplayName + " — " + title;
        if (!string.IsNullOrWhiteSpace(message)) MessageText.Text = message;
        if (!string.IsNullOrWhiteSpace(saveLabel)) SaveButton.Content = saveLabel;
        if (!string.IsNullOrWhiteSpace(discardLabel)) DiscardButton.Content = discardLabel;
        if (discardOnly)
        {
            Title = AppBranding.DisplayName + " — Batalkan perubahan";
            MessageText.Text = "Buang perubahan form dan kembali ke pengaturan tersimpan? Perubahan yang belum disimpan akan hilang.";
            SaveButton.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Records the Save choice and closes the dialog.</summary>
    private void Save_Click(object sender, RoutedEventArgs e) { Choice = UnsavedChangesChoice.Save; Close(); }
    /// <summary>Records the Discard choice and closes the dialog.</summary>
    private void Discard_Click(object sender, RoutedEventArgs e) { Choice = UnsavedChangesChoice.Discard; Close(); }
    /// <summary>Records the Cancel choice and closes the dialog.</summary>
    private void Cancel_Click(object sender, RoutedEventArgs e) { Choice = UnsavedChangesChoice.Cancel; Close(); }

    /// <summary>Lets the custom header drag the dialog.</summary>
    private void OnHeaderMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }
}
