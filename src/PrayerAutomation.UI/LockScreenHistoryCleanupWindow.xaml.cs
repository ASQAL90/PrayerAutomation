using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace PrayerAutomation.UI;

/// <summary>Dialog for selecting which lock-screen history slots to delete.</summary>
internal partial class LockScreenHistoryCleanupWindow : Window
{
    private readonly List<LockScreenHistorySlotViewModel> _items;

    /// <summary>Initializes the dialog with the current user's history slots.</summary>
    internal LockScreenHistoryCleanupWindow(IEnumerable<LockScreenHistorySlot> slots)
    {
        InitializeComponent();
        List<LockScreenHistorySlotViewModel> realItems = slots
            .Select(slot => new LockScreenHistorySlotViewModel(slot))
            .ToList();
        _items = LockScreenHistoryGrid.PadToGrid(realItems, LockScreenHistoryGrid.Columns,
            LockScreenHistorySlotViewModel.Placeholder).ToList();
        SlotsList.ItemsSource = _items;
        int rows = Math.Max(1, LockScreenHistoryGrid.Rows(_items.Count, LockScreenHistoryGrid.Columns));
        Width = Math.Min(1140, Math.Max(640, SystemParameters.WorkArea.Width - 80));
        Height = Math.Min(430 + (rows - 1) * 124,
            Math.Max(360, SystemParameters.WorkArea.Height - 80));
        UpdateSelectionState();
    }

    /// <summary>Slot names selected by the user for deletion.</summary>
    internal IReadOnlyList<string> SelectedSlots { get; private set; } = [];

    /// <summary>Returns the selected real slots, excluding padding cells.</summary>
    internal IReadOnlyList<string> CollectSelectedSlotNames() => SlotsList.SelectedItems
        .OfType<LockScreenHistorySlotViewModel>()
        .Where(item => !item.IsPlaceholder)
        .Select(item => item.SlotName)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private void SlotsList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateSelectionState();

    private void UpdateSelectionState()
    {
        int selected = CollectSelectedSlotNames().Count;
        DeleteButton.IsEnabled = selected > 0;
        DeleteButton.Content = selected > 0 ? "Hapus (" + selected + ")" : "Hapus";
        if (selected == 0)
        {
            StatusText.Text = _items.Count(item => !item.IsPlaceholder) +
                " slot ditemukan. Pilih gambar yang ingin dihapus.";
        }
        else
        {
            StatusText.Text = selected + " slot dipilih.";
        }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> selected = CollectSelectedSlotNames();
        if (selected.Count == 0)
        {
            StatusText.Text = "Pilih minimal satu slot terlebih dahulu.";
            return;
        }
        if (selected.Contains(LockScreenCacheAccess.FallbackSlotName, StringComparer.OrdinalIgnoreCase) &&
            !ConfirmDialog.Ask(this, "Hapus gambar di Slot Z?",
                "Windows menyimpan gambar cadangan di Slot Z. Gambar ini bisa muncul saat Anda memasukkan PIN atau kata sandi. " +
                "Jika dihapus, gambar di layar masuk mungkin berubah.", "Tetap hapus"))
            return;

        SelectedSlots = selected;
        DialogResult = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}

/// <summary>One card in the lock-screen history grid, or a non-selectable padding cell.</summary>
internal sealed class LockScreenHistorySlotViewModel
{
    private LockScreenHistorySlotViewModel()
    {
        SlotName = string.Empty;
        SlotLabel = string.Empty;
        IsPlaceholder = true;
    }

    /// <summary>Creates a card for one real history slot and loads its preview.</summary>
    /// <param name="slot">Slot to display.</param>
    internal LockScreenHistorySlotViewModel(LockScreenHistorySlot slot)
    {
        SlotName = slot.SlotName;
        SlotLabel = slot.SlotName.Equals(LockScreenCacheAccess.FallbackSlotName, StringComparison.OrdinalIgnoreCase)
            ? "Slot Z (cadangan Windows)"
            : slot.SlotName.StartsWith("LockScreen_", StringComparison.OrdinalIgnoreCase)
                ? "Slot " + slot.SlotName["LockScreen_".Length..]
                : slot.SlotName;
        Preview = LoadPreview(slot.MainPath);
    }

    /// <summary>Shared padding cell used to keep the last row at eight cells.</summary>
    internal static LockScreenHistorySlotViewModel Placeholder { get; } = new();

    /// <summary>Real slot name; empty for a padding cell.</summary>
    internal string SlotName { get; }

    /// <summary>Short label shown below the preview.</summary>
    public string SlotLabel { get; }

    /// <summary>Decoded preview, or null when the file cannot be read.</summary>
    public BitmapImage? Preview { get; }

    /// <summary>True for a non-selectable padding cell.</summary>
    public bool IsPlaceholder { get; }

    private static BitmapImage? LoadPreview(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 320;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or FileFormatException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
