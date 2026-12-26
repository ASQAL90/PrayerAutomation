using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PrayerAutomation.UI;

/// <summary>Fixed ten-cell dialog for inspecting and clearing Windows lock-screen cache slots.</summary>
internal partial class LockScreenHistoryCleanupWindow : Window
{
    private readonly List<LockScreenHistoryCellViewModel> _cells = [];
    private readonly DispatcherTimer _refreshTimer;
    private bool _reloading;
    private bool _autoRefreshing;
    private string? _viewFingerprint;

    /// <summary>Initializes the dialog from the fixed A-G, O, P, Z view.</summary>
    internal LockScreenHistoryCleanupWindow(LockScreenHistoryView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        InitializeComponent();
        ApplyView(view);

        Rect area = SystemParameters.WorkArea;
        Width = Math.Min(1140, Math.Max(640, area.Width - 40));
        Height = Math.Min(720, Math.Max(520, area.Height - 40));

        // Windows may replace the active lock-screen image while the dialog is open.
        // Poll like the guided repair window so the "Aktif" badge and the slot previews
        // follow it without a manual reload.
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _refreshTimer.Tick += async (_, _) => await AutoRefreshAsync();
        Loaded += (_, _) => _refreshTimer.Start();
        Closed += (_, _) => _refreshTimer.Stop();
    }

    /// <summary>Reloads slot data from Windows without closing the dialog.</summary>
    internal Func<CancellationToken, Task<LockScreenHistoryView>>? ReloadAsync { get; set; }

    /// <summary>Slot names selected by the user for deletion.</summary>
    internal IReadOnlyList<string> SelectedSlots { get; private set; } = [];

    /// <summary>Fresh slot records selected in the dialog, including any reloaded generation.</summary>
    internal IReadOnlyList<LockScreenHistorySlot> SelectedSlotObjects => _cells
        .Where(cell => cell.IsSelected && cell.CanDelete && cell.Cell.Slot is not null)
        .Select(cell => cell.Cell.Slot!)
        .Distinct()
        .ToArray();

    /// <summary>Returns the selected real slots, excluding empty and policy cells.</summary>
    internal IReadOnlyList<string> CollectSelectedSlotNames() => _cells
        .Where(cell => cell.IsSelected && cell.CanDelete)
        .Select(cell => cell.SlotName)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private void ApplyView(LockScreenHistoryView view, bool force = false)
    {
        string fingerprint = Fingerprint(view);
        if (!force && string.Equals(fingerprint, _viewFingerprint, StringComparison.Ordinal))
        {
            HistoryRefreshStampText.Text = "Diperbarui " + DateTime.Now.ToString("HH:mm:ss") +
                " · otomatis tiap 3 detik";
            return;
        }

        HashSet<string> selected = _cells
            .Where(cell => cell.IsSelected)
            .Select(cell => cell.SlotName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previous = _cells.ToDictionary(cell => cell.SlotName, StringComparer.OrdinalIgnoreCase);
        _cells.Clear();
        foreach (LockScreenHistoryCell cell in view.All)
        {
            // Reuse the card when its content is unchanged so the decoded preview is not
            // thrown away and re-read on every automatic refresh.
            _cells.Add(previous.TryGetValue(cell.SlotName, out LockScreenHistoryCellViewModel? existing) &&
                SameCell(existing.Cell, cell)
                    ? existing
                    : new LockScreenHistoryCellViewModel(cell));
        }
        foreach (LockScreenHistoryCellViewModel cell in _cells)
        {
            if (cell.CanDelete && selected.Contains(cell.SlotName)) cell.IsSelected = true;
        }

        HistoryList.ItemsSource = _cells
            .Where(cell => cell.Cell.Group == LockScreenHistoryGroup.History).ToArray();
        ActiveList.ItemsSource = new[] { CellFor(LockScreenHistoryGroup.Active) };
        PolicyList.ItemsSource = new[] { CellFor(LockScreenHistoryGroup.Policy) };
        SecureList.ItemsSource = new[] { CellFor(LockScreenHistoryGroup.Secure) };

        int filled = _cells.Count(cell => cell.Cell.Group == LockScreenHistoryGroup.History && !cell.IsEmpty);
        HistoryCountText.Text = filled + " dari 7 terisi";
        ApplyStatus(view);
        ApplyUnknownSlots(view);
        UpdateSelection();
        _viewFingerprint = fingerprint;
        HistoryRefreshStampText.Text = "Diperbarui " + DateTime.Now.ToString("HH:mm:ss") +
            " · otomatis tiap 3 detik";
    }

    private static string Fingerprint(LockScreenHistoryView view) =>
        string.Join("\u001e", view.All.Select(cell =>
            cell.SlotName + "\u001f" + cell.IsActive + "\u001f" + cell.CanDelete + "\u001f" +
            cell.StatusText + "\u001f" + cell.DetailText + "\u001f" + cell.UnavailableReason + "\u001f" +
            string.Join("\u001d", cell.Slot?.Files.Select(file =>
                file.Path + ":" + file.Sha256 + ":" + file.LastWriteUtc.Ticks) ?? Array.Empty<string>()))) +
        "\u001e" + view.ManagedByPolicy + "\u001f" + view.StatusMessage + "\u001f" + view.ActiveImageKnown;

    private static bool SameCell(LockScreenHistoryCell left, LockScreenHistoryCell right) =>
        left.SlotName == right.SlotName &&
        left.IsActive == right.IsActive &&
        left.CanDelete == right.CanDelete &&
        left.StatusText == right.StatusText &&
        left.DetailText == right.DetailText &&
        left.UnavailableReason == right.UnavailableReason &&
        SameSlot(left.Slot, right.Slot);

    private static bool SameSlot(LockScreenHistorySlot? left, LockScreenHistorySlot? right)
    {
        if (left is null || right is null) return left is null && right is null;
        return left.SlotName == right.SlotName &&
            left.MainPath == right.MainPath &&
            left.Hash == right.Hash &&
            left.Files.Count == right.Files.Count &&
            left.Files.Zip(right.Files).All(pair =>
                pair.First.Path == pair.Second.Path &&
                pair.First.Sha256 == pair.Second.Sha256 &&
                pair.First.LastWriteUtc == pair.Second.LastWriteUtc);
    }

    private void ApplyStatus(LockScreenHistoryView view)
    {
        bool policyPresent = view.ManagedByPolicy || !view.Policy.IsEmpty || view.Policy.UnavailableReason is not null;
        if (policyPresent)
        {
            StatusText.Text = "Komputer ini dikelola kebijakan organisasi (misalnya \"Force a specific default lock screen and logon image\" atau MDM DeviceLock). " +
                "Pembersihan di sini tidak mengubah kebijakan, dan slot kebijakan tidak disentuh." +
                (string.IsNullOrEmpty(view.StatusMessage) ? string.Empty : " " + view.StatusMessage);
            StatusBanner.SetResourceReference(Border.BackgroundProperty, "CalloutBackgroundBrush");
            StatusBanner.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            StatusBanner.BorderThickness = new Thickness(1);
        }
        else
        {
            StatusText.Text = LocalizationService.T(view.StatusMessage);
            // Track the theme resources instead of caching brush instances, so the
            // banner also follows a theme change while the dialog is open.
            StatusBanner.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
            StatusBanner.SetResourceReference(Border.BorderBrushProperty, "AppBorderBrush");
            StatusBanner.BorderThickness = new Thickness(0);
        }

        LockScreenHistoryCell? active = view.History.FirstOrDefault(cell => cell.IsActive);
        if (active is not null)
            StatusText.Text = Append(StatusText.Text, LocalizationService.Format("Slot {0} berisi gambar yang sedang tampil.", active.Letter));
        else if (view.ActiveImageKnown)
            StatusText.Text = Append(StatusText.Text, LocalizationService.T("Gambar yang sedang tampil tidak cocok dengan slot A–G mana pun."));
        else
            StatusText.Text = Append(StatusText.Text, LocalizationService.T("Gambar yang sedang tampil belum bisa dipastikan dari sini."));
    }

    private void ApplyUnknownSlots(LockScreenHistoryView view)
    {
        if (view.UnknownSlots.Count == 0)
        {
            UnknownSlotsText.Text = string.Empty;
            UnknownSlotsText.Visibility = Visibility.Collapsed;
            return;
        }
        UnknownSlotsText.Text = "Slot lain yang terdeteksi tetapi belum dikenal (" +
            string.Join(", ", view.UnknownSlots) + ") hanya ditampilkan, tidak bisa dihapus dari sini.";
        UnknownSlotsText.Visibility = Visibility.Visible;
    }

    private static string Append(string text, string sentence) =>
        string.IsNullOrWhiteSpace(text) ? sentence : text.TrimEnd() + " " + sentence;

    private LockScreenHistoryCellViewModel CellFor(LockScreenHistoryGroup group) =>
        _cells.First(cell => cell.Cell.Group == group);

    private void SlotCard_Click(object sender, RoutedEventArgs e)
    {
        UpdateSelection();
        if (sender is ToggleButton { DataContext: LockScreenHistoryCellViewModel cell } && cell.IsSelected)
        {
            DetailTitle.Text = "Slot " + cell.Letter + " · " + cell.StatusText;
            DetailFiles.Text = cell.DetailText;
        }
    }

    private void UpdateSelection()
    {
        int selected = CollectSelectedSlotNames().Count;
        DeleteButton.IsEnabled = selected > 0;
        DeleteButton.Content = selected > 0 ? "Hapus (" + selected + ")" : "Hapus";
        LockScreenHistoryCellViewModel? last = _cells.LastOrDefault(cell => cell.IsSelected);
        if (last is null)
        {
            DetailTitle.Text = "Belum ada slot yang dipilih.";
            DetailFiles.Text = string.Empty;
        }
        else
        {
            DetailTitle.Text = "Slot " + last.Letter + " · " + last.StatusText;
            DetailFiles.Text = last.DetailText;
        }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> selected = CollectSelectedSlotNames();
        if (selected.Count == 0)
        {
            DetailTitle.Text = "Pilih minimal satu slot terlebih dahulu.";
            return;
        }
        if (selected.Contains("LockScreen_Z", StringComparer.OrdinalIgnoreCase) &&
            !ConfirmDialog.Ask(this, "Hapus gambar di Slot Z?",
                "Windows menyimpan gambar cadangan di Slot Z. Gambar ini bisa muncul saat Anda memasukkan PIN atau kata sandi. " +
                "Jika dihapus, gambar di layar masuk mungkin berubah.", "Tetap hapus"))
            return;
        if (selected.Contains("LockScreen_O", StringComparer.OrdinalIgnoreCase) &&
            !ConfirmDialog.Ask(this, "Hapus gambar aktif (O)?",
                "Slot O berisi salinan gambar yang sedang dipakai Windows. Sumber asli Anda tidak dihapus, " +
                "tetapi gambar layar kunci bisa berubah sampai Windows memperbaruinya.", "Tetap hapus"))
            return;

        SelectedSlots = selected;
        DialogResult = true;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (_reloading || ReloadAsync is null) return;
        _reloading = true;
        ReloadButton.IsEnabled = false;
        ReloadButton.Content = "Memuat…";
        try
        {
            StatusText.Text = "Memuat ulang daftar slot…";
            LockScreenHistoryView view = await ReloadAsync(CancellationToken.None);
            ApplyView(view, force: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText.Text = "Daftar slot belum bisa dimuat ulang: " + ex.Message;
        }
        finally
        {
            ReloadButton.Content = "Muat ulang";
            ReloadButton.IsEnabled = true;
            _reloading = false;
        }
    }

    /// <summary>
    /// Refreshes the slot list in the background so the active badge and previews follow
    /// Windows without a manual reload. A failed poll keeps the last good list on screen.
    /// </summary>
    private async Task AutoRefreshAsync()
    {
        if (_reloading || _autoRefreshing || ReloadAsync is null || !IsVisible) return;
        _autoRefreshing = true;
        try
        {
            LockScreenHistoryView view = await ReloadAsync(CancellationToken.None);
            ApplyView(view);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLogger.Write("lock-screen.history-auto-refresh", ex);
        }
        finally
        {
            _autoRefreshing = false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseDialog();

    private void Close_Click(object sender, RoutedEventArgs e) => CloseDialog();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseDialog();
            e.Handled = true;
        }
        else if (e.Key == Key.System && e.SystemKey == Key.F4 &&
                 (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
        {
            // WindowStyle=None hides the title bar, so make the standard close gesture explicit.
            CloseDialog();
            e.Handled = true;
        }
    }

    private void CloseDialog()
    {
        try { DialogResult = false; }
        catch (InvalidOperationException) { Close(); }
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}

/// <summary>One card in the fixed ten-cell history dialog.</summary>
internal sealed class LockScreenHistoryCellViewModel : INotifyPropertyChanged
{
    private bool _isSelected;

    /// <summary>Creates a card for one cell and loads its preview.</summary>
    internal LockScreenHistoryCellViewModel(LockScreenHistoryCell cell)
    {
        Cell = cell;
        Preview = cell.Slot is null ? null : LoadPreview(cell.Slot.MainPath);
    }

    /// <summary>Underlying cell model.</summary>
    internal LockScreenHistoryCell Cell { get; }

    /// <summary>Real slot name.</summary>
    public string SlotName => Cell.SlotName;

    /// <summary>Short letter shown below the preview.</summary>
    public string Letter => Cell.Letter;

    /// <summary>File summary shown below the letter.</summary>
    public string StatusText => LocalizationService.T(Cell.StatusText);

    /// <summary>Badge for an active image, the PIN page, or a policy image.</summary>
    public string BadgeText => LocalizationService.T(Cell.BadgeText);

    /// <summary>True when the user may remove this cell.</summary>
    public bool CanDelete => Cell.CanDelete;

    /// <summary>Localized label shown for an empty slot.</summary>
    public string EmptyText => LocalizationService.T("Kosong");

    /// <summary>True when Windows has no supported image in this cell.</summary>
    public bool IsEmpty => Cell.IsEmpty;

    /// <summary>Per-file summary shown in the detail panel.</summary>
    public string DetailText => LocalizationService.T(Cell.DetailText);

    /// <summary>Decoded preview, or null when the file cannot be read.</summary>
    public BitmapImage? Preview { get; }

    /// <summary>Whether the user checked this card.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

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
