using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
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
        _items = slots.Select(slot => new LockScreenHistorySlotViewModel(slot)).ToList();
        SlotsList.ItemsSource = _items;
        StatusText.Text = _items.Count + " slot ditemukan. Pilih gambar sholat yang ingin dihapus.";
    }

    /// <summary>Slot names selected by the user for deletion.</summary>
    internal IReadOnlyList<string> SelectedSlots { get; private set; } = [];

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        string[] selected = _items.Where(item => item.IsSelected).Select(item => item.SlotName).ToArray();
        if (selected.Length == 0)
        {
            StatusText.Text = "Pilih minimal satu slot terlebih dahulu.";
            return;
        }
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

    /// <summary>View model for one history slot with a preview and selection state.</summary>
    private sealed class LockScreenHistorySlotViewModel : INotifyPropertyChanged
    {
        private bool _isSelected;

        internal LockScreenHistorySlotViewModel(LockScreenHistorySlot slot)
        {
            SlotName = slot.SlotName;
            CreatedText = slot.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            HashShort = slot.Hash.Length > 16 ? slot.Hash[..16] + "…" : slot.Hash;
            try { Preview = LoadPreview(slot.MainPath); }
            catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException) { }
        }

        internal string SlotName { get; }
        internal string CreatedText { get; }
        internal string HashShort { get; }
        internal BitmapImage? Preview { get; }
        internal bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private static BitmapImage LoadPreview(string path)
        {
            using FileStream stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.DecodePixelWidth = 180;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
    }
}
