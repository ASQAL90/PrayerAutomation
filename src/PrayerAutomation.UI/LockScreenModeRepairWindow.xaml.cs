using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PrayerAutomation.UI;

/// <summary>
/// Guided window for the three lock-screen repair flows. It follows the approved 2.9.8
/// layout: preview and categories on the left, one guide with at most two steps per
/// category in the middle, live status and step notes on the right, and Tutup in the
/// top-right corner of a draggable custom header.
/// </summary>
internal partial class LockScreenModeRepairWindow : Window
{
    private enum RepairCategory
    {
        Picture,
        Slideshow,
        Spotlight
    }

    private enum RepairActionKind
    {
        SwitchPicture,
        SwitchSlideshow,
        SwitchSpotlight,
        PickPicture,
        ReloadLockApp,
        SpotlightReset,
        SpotlightVerify
    }

    private sealed record RepairStep(string Title, string Description, string? Reason,
        string? ActionLabel, RepairActionKind? Action, bool Done, string DoneText, bool CanAct = true);

    private readonly LockScreenModeRepair _repair;
    private readonly Func<bool>? _hasPendingRecovery;
    private readonly DispatcherTimer _timer;
    private readonly List<string> _log = [];
    private readonly LockScreenRepairCompletionState _completionState = new();

    private LockScreenRepairStatus? _status;
    private RepairCategory _selected = RepairCategory.Picture;
    private bool _categoryInitialized;
    private bool _categorySelectedByUser;
    private bool _pending;
    private LockScreenRepairRecoveryState _recoveryState = LockScreenRepairRecoveryState.None;
    private bool _busy;
    private bool _spotlightResetDone;
    private bool _spotlightVerified;
    private bool _slideshowReloaded;
    private bool _settingsFallbackAvailable;
    private bool _logDirty;
    private bool _inspecting;
    private Task? _refreshInFlight;
    private string? _previewKey;
    private LockScreenRepairStatus? _renderedStatus;
    private string? _renderedStepsKey;
    private readonly List<TextBlock> _statusLabels = [];
    private readonly List<TextBlock> _statusValues = [];
    private readonly List<Grid> _statusRows = [];
    private readonly List<TextBlock> _logRows = [];
    private Action? _themeChanged;

    /// <summary>Initializes the repair window.</summary>
    /// <param name="hasPendingRecovery">Returns true while an unfinished image transaction must be resolved first.</param>
    internal LockScreenModeRepairWindow(Func<bool>? hasPendingRecovery = null)
    {
        InitializeComponent();
        Title = L(Title);
        Icon = App.LoadApplicationIcon();
        _hasPendingRecovery = hasPendingRecovery;
        _repair = new LockScreenModeRepair(trace: AppLogger.WriteInfo);

        Rect area = SystemParameters.WorkArea;
        Width = Math.Min(1080, Math.Max(880, area.Width - 40));
        Height = Math.Min(680, Math.Max(560, area.Height - 40));

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) =>
        {
            AppendLog("Status dibaca otomatis (tiap 3 detik).");
            await RefreshAsync();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
        Activated += async (_, _) => await RefreshAsync();

        // Rows and badges are built in code, so they keep the palette they were created
        // with. Rebuild them when the user switches theme while this window is open.
        if (Application.Current is App app)
        {
            _themeChanged = () =>
            {
                _renderedStatus = null;
                _renderedStepsKey = null;
                // Code-built rows keep the brush instance they were created with, so
                // drop them and rebuild against the new palette.
                StatusList.Children.Clear();
                _statusLabels.Clear();
                _statusValues.Clear();
                _statusRows.Clear();
                LogList.Children.Clear();
                _logRows.Clear();
                if (_status is { } status)
                {
                    Render(status);
                    _renderedStatus = status;
                }
            };
            app.ThemeChanged += _themeChanged;
            Closed += (_, _) => app.ThemeChanged -= _themeChanged;
        }
    }

    /// <summary>Last message produced by an action or status check.</summary>
    internal string? ResultMessage { get; private set; }

    /// <summary>Translates dynamic text before it is assigned to a control, avoiding a source-language flash.</summary>
    private static string L(string? text) => LocalizationService.T(text);

    /// <summary>
    /// Shares one inspection between the timer, window activation, and the refresh
    /// button. A click that arrives during an inspection waits for it instead of being
    /// dropped, which is what made the step buttons look dead.
    /// </summary>
    private Task RefreshAsync()
    {
        if (_refreshInFlight is { IsCompleted: false }) return _refreshInFlight;
        _refreshInFlight = RefreshCoreAsync();
        return _refreshInFlight;
    }

    private async Task RefreshCoreAsync()
    {
        // An action owns the Windows state until it finishes; do not inspect halfway through.
        if (_busy || _inspecting) return;
        _inspecting = true;
        LockScreenRepairStatus? fresh = null;
        try
        {
            LockScreenRepairStatus status = await Task.Run(() => _repair.Inspect(CancellationToken.None));
            bool pending = _hasPendingRecovery?.Invoke() == true || status.RestoreBlocked;
            // Follow the Windows mode only once. Pressing "Jadikan Picture sekarang" inside
            // the Spotlight flow used to move the whole guide to Picture on the next tick.
            if (LockScreenRepairCategoryPolicy.ShouldAdoptWindowsMode(_categoryInitialized,
                    _categorySelectedByUser, status.FlagsReadable && status.Mode != LockScreenBackgroundMode.Unknown))
            {
                _selected = CategoryForMode(status.Mode);
                _categoryInitialized = true;
            }
            _status = status;
            _recoveryState = LockScreenRepairRecoveryPolicy.Resolve(pending, status.RestoreBlocked);
            _pending = _recoveryState != LockScreenRepairRecoveryState.None;
            PruneCompletedCategories(status);
            PromoteVerifiedCompletion(status);
            fresh = status;
        }
        catch (Exception ex) when (LockScreenRepairFailurePolicy.IsHandled(ex))
        {
            AppLogger.Write("lock-screen.mode-repair-inspect", ex);
            _status = null;
            _completionState.InvalidateAfterInspectionFailure();
            _recoveryState = LockScreenRepairRecoveryState.Active;
            _pending = true;
            ModeNameText.Text = L(LockScreenModeNames.Short(LockScreenBackgroundMode.Unknown));
            WarnText.Text = L("Status layar kunci tidak bisa dibaca sekarang. " + ex.Message);
            WarnBox.Visibility = Visibility.Visible;
            StatusList.Children.Clear();
            StepList.Children.Clear();
            RenderDoneBanner();
            GuideStageChip.Visibility = Visibility.Collapsed;
            GuideStageText.Text = "";
            PictureCategoryState.Text = L("Status belum dapat diverifikasi");
            SlideshowCategoryState.Text = L("Status belum dapat diverifikasi");
            SpotlightCategoryState.Text = L("Status belum dapat diverifikasi");
        }
        finally
        {
            _inspecting = false;
        }

        // Rendering while the guard was still set disabled every step button and nothing
        // re-enabled them, so the window looked dead. Render once the guard is released.
        if (fresh is not null)
        {
            // The three-second refresh must not rebuild the whole step list when nothing
            // changed; rebuilding it is what made the form flicker.
            if (!Equals(fresh, _renderedStatus) || _logDirty)
                Render(fresh);
            else
                RefreshStampText.Text = L("Diperbarui " + DateTime.Now.ToString("HH:mm:ss") +
                    " · otomatis tiap 3 detik");
            _renderedStatus = fresh;
        }
    }

    private void PruneCompletedCategories(LockScreenRepairStatus status)
    {
        // A finished category stays finished only while the same verified evidence
        // that produced its banner still holds.
        foreach (LockScreenBackgroundMode mode in _completionState.CompletedCategories.ToArray())
        {
            RepairCategory category = CategoryForMode(mode);
            if (!CategorySatisfied(category, status)) _completionState.Remove(mode);
        }
    }

    private bool CategorySatisfied(RepairCategory category, LockScreenRepairStatus status) => category switch
    {
        // The installed image and its provenance are on disk, so a restart of the app or
        // of this window does not lose the proof. Windows may report a cache copy, which
        // is why the provenance match is based on content.
        RepairCategory.Picture => LockScreenRepairCompletionPolicy.IsPictureComplete(
            status.Mode, status.PreviousSource, _recoveryState, status.ManagedByPolicy,
            status.PolicyStatusReadable),
        RepairCategory.Slideshow => LockScreenRepairCompletionPolicy.IsSlideshowComplete(
            status.Mode, _recoveryState, status.ManagedByPolicy, status.SlideshowRingVerified,
            status.PolicyStatusReadable),
        _ => _spotlightVerified && LockScreenRepairCompletionPolicy.IsSpotlightComplete(
            status.Mode, status.PreviousSource, _recoveryState, status.ManagedByPolicy,
            status.SpotlightImageVerified, status.PolicyStatusReadable)
    };

    private void PromoteVerifiedCompletion(LockScreenRepairStatus status)
    {
        foreach (RepairCategory category in new[]
        {
            RepairCategory.Picture,
            RepairCategory.Slideshow,
            RepairCategory.Spotlight
        })
        {
            if (CategorySatisfied(category, status)) _completionState.MarkDone(ModeForCategory(category));
        }
    }

    private static RepairCategory CategoryForMode(LockScreenBackgroundMode mode) => mode switch
    {
        LockScreenBackgroundMode.Slideshow => RepairCategory.Slideshow,
        LockScreenBackgroundMode.Spotlight => RepairCategory.Spotlight,
        _ => RepairCategory.Picture
    };

    private static LockScreenBackgroundMode ModeForCategory(RepairCategory category) => category switch
    {
        RepairCategory.Slideshow => LockScreenBackgroundMode.Slideshow,
        RepairCategory.Spotlight => LockScreenBackgroundMode.Spotlight,
        _ => LockScreenBackgroundMode.Picture
    };

    private static string CategoryName(RepairCategory category) => category switch
    {
        RepairCategory.Slideshow => "Slideshow (tayangan slide)",
        RepairCategory.Spotlight => "Spotlight",
        _ => "Picture (gambar)"
    };

    private bool IsDone(RepairCategory category) => _completionState.IsDone(ModeForCategory(category));

    private void Render(LockScreenRepairStatus status)
    {
        ModeNameText.Text = L(status.FlagsReadable
            ? LockScreenModeNames.Short(status.Mode)
            : LockScreenModeNames.Short(LockScreenBackgroundMode.Unknown));
        RefreshStampText.Text = L("Diperbarui " + DateTime.Now.ToString("HH:mm:ss") + " · otomatis tiap 3 detik");

        RenderPreview(status);
        UpdateSettingsFallbackVisibility();
        RenderCategories(status);
        RenderWarn(status);
        RenderStatusList(status);
        RenderGuide(status);
        RenderDoneBanner();
        if (_logDirty)
        {
            RenderLog();
            _logDirty = false;
        }
    }

    private void RenderPreview(LockScreenRepairStatus status)
    {
        bool policy = status.ManagedByPolicy && status.PolicyStatusReadable;
        string label = !status.PolicyStatusReadable
            ? "Status kebijakan belum terbaca"
            : policy ? "Gambar kebijakan" : LockScreenModeRepair.DescribeSource(status.PreviousSource);
        PreviewBadgeText.Text = L(label);
        PreviewBadge.Background = status.PreviousSource == LockScreenRepairSource.Application && !policy
            ? (Brush)FindResource("CalloutBackgroundBrush")
            : (Brush)FindResource("SurfaceAltBrush");
        PreviewBadge.Visibility = Visibility.Visible;

        string? path = status.CurrentImagePath;
        // The path stays out of the panel because it used to wrap into several lines and
        // push the category buttons down. It is still available on hover.
        PreviewBox.ToolTip = path is null
            ? L(status.CurrentImageError ?? "Gambar layar kunci belum terbaca.")
            : path + (status.CurrentImageSha256 is { Length: > 0 } sha ? "\nSHA-256: " + sha : string.Empty);

        if (path is null || !File.Exists(path))
        {
            PreviewImage.Source = null;
            PreviewEmptyText.Visibility = Visibility.Visible;
            PreviewEmptyText.Text = L(status.CurrentImageError ?? "Belum terbaca");
            _previewKey = null;
            return;
        }

        try
        {
            var info = new FileInfo(path);
            string key = info.FullName + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
            if (!string.Equals(key, _previewKey, StringComparison.Ordinal))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.UriSource = new Uri(info.FullName);
                image.EndInit();
                image.Freeze();
                PreviewImage.Source = image;
                _previewKey = key;
            }
            PreviewEmptyText.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or
            ArgumentException or FileFormatException or InvalidOperationException)
        {
            PreviewImage.Source = null;
            PreviewEmptyText.Visibility = Visibility.Visible;
            PreviewEmptyText.Text = L("Pratinjau tidak tersedia");
            _previewKey = null;
        }
    }

    private void RenderCategories(LockScreenRepairStatus status)
    {
        RenderCategory(RepairCategory.Picture, PictureCategoryButton, PictureCategoryState, status);
        RenderCategory(RepairCategory.Slideshow, SlideshowCategoryButton, SlideshowCategoryState, status);
        RenderCategory(RepairCategory.Spotlight, SpotlightCategoryButton, SpotlightCategoryState, status);
    }

    private void RenderCategory(RepairCategory category, Button button, TextBlock stateText,
        LockScreenRepairStatus status)
    {
        bool isSelected = _selected == category;
        button.BorderThickness = new Thickness(isSelected ? 2 : 1);
        if (isSelected)
        {
            // Track the palette so a theme change while the window is open keeps the
            // selected card readable.
            button.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
            button.SetResourceReference(Control.BackgroundProperty, "CalloutBackgroundBrush");
        }
        else
        {
            // Falling back to the application style keeps the hover and pressed
            // feedback that a hard-coded brush would hide.
            button.ClearValue(Control.BorderBrushProperty);
            button.ClearValue(Control.BackgroundProperty);
        }
        button.FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal;

        bool live = status.Mode == ModeForCategory(category);
        bool problem = live && (status.PreviousSource == LockScreenRepairSource.Application || _pending ||
            !status.PolicyStatusReadable);
        stateText.Text = L(!status.PolicyStatusReadable
            ? "Status kebijakan belum dapat dipastikan"
            : status.ManagedByPolicy
                ? "Dinonaktifkan: kebijakan organisasi"
            : _recoveryState == LockScreenRepairRecoveryState.Active
                ? "Transaksi aktif · tunggu pemulihan"
                : _recoveryState == LockScreenRepairRecoveryState.Blocked
                    ? "Pemulihan terblokir · perlu diperbaiki"
                    : IsDone(category)
                        ? "Selesai · perbaikan tuntas"
                        : live
                            ? problem ? "Mode Windows · perlu diperbaiki" : "Mode Windows saat ini"
                            : category == RepairCategory.Spotlight
                                ? "Bukan mode aktif · pindah mode dipandu"
                                : "Bukan mode aktif");
        stateText.Foreground = (Brush)FindResource(problem && !IsDone(category) ? "WarningTextBrush" : "MutedTextBrush");
    }

    private void RenderWarn(LockScreenRepairStatus status)
    {
        string? message = !status.PolicyStatusReadable
            ? "Status kebijakan Windows belum dapat dipastikan. Aplikasi tidak mengubah gambar atau mode sampai " +
              "status tersebut dapat dibaca."
            : status.ManagedByPolicy
                ? "Gambar dan mode layar kunci dikelola organisasi (Group Policy atau MDM). Aplikasi tidak mengganti " +
                  "kebijakan ini atau mode yang dipakainya."
                : _recoveryState == LockScreenRepairRecoveryState.Active
                ? "Transaksi gambar masih berjalan. Selesaikan atau batalkan pemulihan di Pengaturan sebelum " +
                  "mengubah gambar atau mode lagi."
                : _recoveryState == LockScreenRepairRecoveryState.Blocked
                    ? "Pemulihan tertahan karena gambar semula belum bisa diverifikasi. Panduan Picture di " +
                      "kolom tengah bisa memasang foto milik Anda dan menutup catatan yang terblokir."
                    : status.PreviousSource == LockScreenRepairSource.Application
                        ? "Sumber gambar Picture masih memakai berkas aplikasi dan gambar semula belum dapat " +
                          "diverifikasi. Panduan di kolom tengah bisa memperbaikinya."
                        : null;
        WarnText.Text = L(message ?? "");
        WarnBox.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderStatusList(LockScreenRepairStatus status)
    {
        var values = new List<string>
        {
            LockScreenModeNames.Describe(status.Mode),
            !status.PolicyStatusReadable
                ? "status kebijakan belum terbaca"
                : status.ManagedByPolicy
                    ? "dikelola kebijakan"
                    : _recoveryState == LockScreenRepairRecoveryState.Active
                        ? LockScreenModeRepair.DescribeSource(status.PreviousSource) + " · transaksi aktif"
                        : _recoveryState == LockScreenRepairRecoveryState.Blocked
                            ? LockScreenModeRepair.DescribeSource(status.PreviousSource) + " · pemulihan terblokir"
                            : LockScreenModeRepair.DescribeSource(status.PreviousSource),
            !status.PolicyStatusReadable
                ? "tidak dapat dipastikan"
                : status.ManagedByPolicy
                    ? "ya · " + (string.IsNullOrWhiteSpace(status.PolicySource)
                        ? "sumber tidak bernama"
                        : status.PolicySource)
                    : "tidak terdeteksi",
            "pengguna " + status.UserCacheSlots + " · mesin " + status.MachineCacheSlots,
            (status.SpotlightSettingsPresent ? "settings.dat ada" : "settings.dat tidak ada") +
                " · Assets " + status.SpotlightAssetCount + " · Staged " + status.SpotlightStagedCount,
            status.LockApp.Detail
        };
        var labels = new List<string>
        {
            "Mode Windows", "Sumber gambar tersimpan", "Kebijakan",
            "Slot cache", "Spotlight", "LockApp"
        };
        // The evidence line is the difference between "Spotlight is on" and "the image on
        // screen is Windows' Spotlight image", so it belongs in the status panel.
        string? evidence = status.Mode switch
        {
            LockScreenBackgroundMode.Spotlight => status.SpotlightEvidence,
            LockScreenBackgroundMode.Slideshow => status.SlideshowEvidence,
            _ => null
        };
        values.Add(evidence ?? "");
        labels.Add("Bukti mode");

        if (_statusValues.Count == 0)
        {
            for (int index = 0; index < values.Count; index++)
            {
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var key = new TextBlock
                {
                    Text = L(labels[index]),
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("MutedTextBrush"),
                    TextWrapping = TextWrapping.Wrap
                };
                var text = new TextBlock
                {
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 14
                };
                Grid.SetColumn(text, 1);
                grid.Children.Add(key);
                grid.Children.Add(text);
                StatusList.Children.Add(grid);
                _statusLabels.Add(key);
                _statusValues.Add(text);
                _statusRows.Add(grid);
            }
        }

        // Update text in place. Clearing and rebuilding the rows on every status change
        // is what made the right-hand panel flash while the automatic refresh ran.
        for (int index = 0; index < values.Count; index++)
        {
            _statusValues[index].Text = L(values[index]);
            // Keep the row count stable across mode switches; hide only the empty one.
            _statusRows[index].Visibility =
                values[index].Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void RenderGuide(LockScreenRepairStatus status)
    {
        GuideTitleText.Text = L("Panduan: " + CategoryName(_selected));
        bool done = IsDone(_selected);

        ColorChip();
        RenderSteps(status, done);
    }

    private void ColorChip()
    {
        bool done = IsDone(_selected);
        string? chip = _selected == RepairCategory.Spotlight
            ? done ? "Selesai · perbaikan tuntas"
                : _spotlightResetDone ? "Tahap 2 dari 2 · kembali ke Spotlight" : "Tahap 1 dari 2 · siapkan Picture"
            : done ? "Selesai · perbaikan tuntas" : null;
        GuideStageChip.Visibility = chip is null ? Visibility.Collapsed : Visibility.Visible;
        GuideStageText.Text = L(chip ?? "");
        GuideStageText.Foreground = (Brush)FindResource(done ? "SuccessTextBrush" : "MutedTextBrush");
        GuideStageChip.BorderBrush = (Brush)FindResource(done ? "SuccessTextBrush" : "AppBorderBrush");
    }

    private void RenderSteps(LockScreenRepairStatus status, bool categoryDone)
    {
        IReadOnlyList<RepairStep> steps = StepsFor(status, categoryDone);
        int nextIndex = categoryDone ? -1 : IndexOfNextStep(steps);
        string key = _selected + "|" + categoryDone + "|" + _recoveryState + "|" +
            status.ManagedByPolicy + "|" + status.PolicyStatusReadable + "|" +
            string.Join("\u001e", steps.Select(step =>
                step.Title + "\u001f" + step.Description + "\u001f" + step.Reason + "\u001f" +
                step.ActionLabel + "\u001f" + step.Action + "\u001f" + step.Done + "\u001f" +
                step.DoneText + "\u001f" + step.CanAct));
        // The three-second refresh must not rebuild the step list when its content and
        // button state are unchanged; that rebuild is what made the form flicker.
        if (string.Equals(key, _renderedStepsKey, StringComparison.Ordinal)) return;
        _renderedStepsKey = key;
        StepList.Children.Clear();
        for (int index = 0; index < steps.Count; index++)
            StepList.Children.Add(BuildStep(index, steps[index], index == nextIndex, categoryDone,
                status.ManagedByPolicy, status.PolicyStatusReadable));
    }

    private static int IndexOfNextStep(IReadOnlyList<RepairStep> steps)
    {
        for (int index = 0; index < steps.Count; index++)
        {
            if (!steps[index].Done && steps[index].Action is not null) return index;
        }
        return -1;
    }

    private IReadOnlyList<RepairStep> StepsFor(LockScreenRepairStatus status, bool categoryDone)
    {
        bool live = status.Mode == ModeForCategory(_selected);
        bool activeRecovery = _recoveryState == LockScreenRepairRecoveryState.Active;
        bool blockedRecovery = _recoveryState == LockScreenRepairRecoveryState.Blocked;
        string? blockedReason = !status.PolicyStatusReadable
            ? "Status kebijakan Windows belum dapat dipastikan."
            : status.ManagedByPolicy
                ? "Dikelola kebijakan organisasi."
                : activeRecovery
                ? "Transaksi gambar masih aktif. Selesaikan lewat Kembalikan gambar semula dulu."
                : blockedRecovery
                    ? "Pemulihan masih terblokir. Selesaikan lewat Picture terlebih dahulu."
                    : null;
        var steps = new List<RepairStep>(2);

        if (_selected == RepairCategory.Picture)
        {
            steps.Add(new RepairStep("Pastikan mode Picture",
                "Windows harus di mode Picture agar sumber gambarnya bisa diganti dan diperiksa.",
                live ? null : blockedReason, live ? null : "Jadikan Picture sekarang",
                live ? null : RepairActionKind.SwitchPicture, live, "Windows sudah Picture"));
            steps.Add(new RepairStep("Pasang ulang foto asli",
                "Salinan baru dibuat dan hash-nya diperiksa sebelum dipasang lewat penyetel gambar Windows.",
                live
                    ? _recoveryState == LockScreenRepairRecoveryState.Active
                        ? "Transaksi masih berjalan; pemulihan harus diselesaikan lebih dahulu."
                        : status.ManagedByPolicy
                            ? blockedReason
                            : null
                    : "Menunggu mode Picture.",
                "Pilih foto asli…", RepairActionKind.PickPicture,
                categoryDone || LockScreenRepairCompletionPolicy.IsPictureComplete(
                    status.Mode, status.PreviousSource, _recoveryState, status.ManagedByPolicy,
                    status.PolicyStatusReadable),
                "Sumber gambar Picture milik pengguna", live));
            return steps;
        }

        if (_selected == RepairCategory.Slideshow)
        {
            steps.Add(new RepairStep("Pastikan mode Slideshow",
                "Album yang sudah dipilih di Windows dipakai apa adanya; aplikasi hanya memindahkan mode lewat " +
                "flag Windows, lalu memeriksanya.",
                live ? null : blockedReason, live ? null : "Jadikan Slideshow sekarang",
                live ? null : RepairActionKind.SwitchSlideshow, live, "Windows sudah Slideshow"));
            // After a confirmed reload, LockApp is normally gone until the next Win+L.
            // Waiting on the lock screen is the expected next act, not a failure.
            string? reloadReason = !live
                ? "Menunggu mode Slideshow."
                : !status.SlideshowRingVerified && _slideshowReloaded
                    ? "Gambar album belum tampil di cache Windows. Kunci layar sekali (Win+L), lalu kembali; " +
                      "status selesai muncul otomatis."
                    : null;
            steps.Add(new RepairStep("Muat ulang LockApp",
                "LockApp yang sedang berjalan di sesi ini dihentikan setelah path dan sesinya diperiksa. " +
                "Bila belum berjalan, tidak ada proses lama yang perlu dihentikan.",
                reloadReason,
                "Muat ulang LockApp", RepairActionKind.ReloadLockApp,
                categoryDone || LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    status.Mode, _recoveryState, status.ManagedByPolicy, status.SlideshowRingVerified,
                    status.PolicyStatusReadable),
                "Windows menampilkan gambar dari album", live));
            return steps;
        }

        if (!_spotlightResetDone)
        {
            steps.Add(new RepairStep("Tahap 1 · Pindahkan ke Picture",
                "Berkas state Spotlight dikunci selama Spotlight aktif, jadi aplikasi memindahkan mode ke " +
                "Picture dulu.",
                status.Mode == LockScreenBackgroundMode.Picture ? null : blockedReason,
                status.Mode == LockScreenBackgroundMode.Picture ? null : "Jadikan Picture sekarang",
                status.Mode == LockScreenBackgroundMode.Picture ? null : RepairActionKind.SwitchPicture,
                status.Mode == LockScreenBackgroundMode.Picture, "Windows sudah Picture"));
            steps.Add(new RepairStep("Tahap 1 · Cadangkan & reset",
                "settings.dat, settings.dat.LOG1, settings.dat.LOG2, dan roaming.lock dipindahkan ke cadangan " +
                "ber-hash.",
                status.Mode == LockScreenBackgroundMode.Picture
                    ? null
                    : "Butuh mode Picture.",
                "Cadangkan & reset", RepairActionKind.SpotlightReset,
                _spotlightResetDone, "State Spotlight sudah dicadangkan",
                status.Mode == LockScreenBackgroundMode.Picture));
            return steps;
        }

        steps.Add(new RepairStep("Tahap 2 · Kembalikan ke Spotlight",
            "Aplikasi mengembalikan mode ke Spotlight, lalu memeriksa apakah Windows memakai gambar Spotlight lagi.",
            status.Mode == LockScreenBackgroundMode.Spotlight ? null : blockedReason,
            status.Mode == LockScreenBackgroundMode.Spotlight ? null : "Jadikan Spotlight sekarang",
            status.Mode == LockScreenBackgroundMode.Spotlight ? null : RepairActionKind.SwitchSpotlight,
            status.Mode == LockScreenBackgroundMode.Spotlight, "Windows sudah Spotlight"));
        steps.Add(new RepairStep("Tahap 2 · Selesaikan reset",
            "Memeriksa mode, gambar aktif, dan sumber gambar. Bila lolos, jendela menandai selesai dan " +
            "menyorot tombol Tutup.",
            status.Mode == LockScreenBackgroundMode.Spotlight
                ? null
                : "Butuh mode Spotlight.",
            "Selesaikan reset", RepairActionKind.SpotlightVerify,
            categoryDone || (_spotlightVerified && LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                status.Mode, status.PreviousSource, _recoveryState, status.ManagedByPolicy,
                status.SpotlightImageVerified, status.PolicyStatusReadable)),
            "Spotlight sudah diperiksa", status.Mode == LockScreenBackgroundMode.Spotlight));
        return steps;
    }

    private Border BuildStep(int index, RepairStep step, bool isNext, bool categoryDone,
        bool managedByPolicy, bool policyStatusReadable)
    {
        var badge = new Border { Style = (Style)FindResource("StepNumber") };
        badge.Child = new TextBlock
        {
            Text = step.Done || categoryDone ? "✓" : (index + 1).ToString(),
            FontSize = 10.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource(step.Done || categoryDone ? "SuccessTextBrush" : "PrimaryTextBrush")
        };

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock { Text = L(step.Title), Style = (Style)FindResource("StepTitle") });
        if (isNext)
        {
            titleRow.Children.Add(new Border
            {
                Background = (Brush)FindResource("CalloutBackgroundBrush"),
                BorderBrush = (Brush)FindResource("AccentBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 0, 5, 0),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = L("Langkah berikutnya"),
                    FontSize = 9.5,
                    Foreground = (Brush)FindResource("MutedTextBrush")
                }
            });
        }

        var body = new StackPanel();
        body.Children.Add(titleRow);
        body.Children.Add(new TextBlock { Text = L(step.Description), Style = (Style)FindResource("StepDesc") });

        bool stepDone = step.Done || categoryDone;
        if (stepDone)
        {
            body.Children.Add(new TextBlock
            {
                Text = "✓ " + L(step.DoneText),
                Style = (Style)FindResource("DoneMark")
            });
        }
        else if (step.Action is { } action)
        {
            bool actionsAllowed = ActionAllowed(action);
            string? reason = actionsAllowed
                ? step.Reason
                : !policyStatusReadable
                    ? "Status kebijakan Windows belum dapat dipastikan."
                    : managedByPolicy
                        ? "Dikelola kebijakan organisasi."
                        : _recoveryState == LockScreenRepairRecoveryState.Blocked
                        ? "Pemulihan masih terblokir. Selesaikan lewat Picture terlebih dahulu."
                        : "Transaksi gambar masih aktif. Selesaikan lewat Kembalikan gambar semula dulu.";
            if (!string.IsNullOrWhiteSpace(reason))
            {
                body.Children.Add(new TextBlock
                {
                    Text = L(reason),
                    Style = (Style)FindResource("StepDesc"),
                    Foreground = (Brush)FindResource("WarningTextBrush")
                });
            }
            var button = new Button
            {
                Content = L(step.ActionLabel),
                Style = (Style)FindResource("StepAction"),
                Tag = action,
                IsEnabled = !_busy && actionsAllowed && step.CanAct
            };
            if (isNext)
            {
                button.FontWeight = FontWeights.SemiBold;
                button.BorderBrush = (Brush)FindResource("AccentBrush");
            }
            button.Click += StepAction_Click;
            body.Children.Add(button);
        }

        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(badge);
        Grid.SetColumn(body, 1);
        content.Children.Add(body);

        var card = new Border
        {
            Style = (Style)FindResource("StepCard"),
            BorderThickness = new Thickness(isNext ? 2 : 1),
            BorderBrush = (Brush)FindResource(isNext ? "AccentBrush" : "AppBorderBrush")
        };
        card.Child = content;
        return card;
    }

    private void RenderDoneBanner()
    {
        bool done = IsDone(_selected) && _status is { } status && CategorySatisfied(_selected, status);
        DoneBanner.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        // Only the Tag changes here. Setting Background or Foreground locally used to
        // beat the theme triggers, so hover did nothing and the pressed state painted
        // white text on a white background.
        if (!done)
        {
            CloseButton.Tag = null;
            return;
        }
        CloseButton.Tag = "done";

        DoneSummaryText.Text = L(_selected switch
        {
            RepairCategory.Picture => "Gambar Picture terverifikasi memakai foto milik pengguna.",
            RepairCategory.Slideshow => "Mode Slideshow aktif dan proses LockApp terverifikasi dimuat ulang.",
            _ => "Spotlight aktif, aset tersedia, dan sumber gambar aplikasi tidak teridentifikasi."
        });
        DoneChecksText.Text = L(_selected switch
        {
            RepairCategory.Picture => "• Mode Windows: Picture\n• Sumber gambar Picture: milik pengguna\n" +
                                      "• Hash sumber dan gambar aktif cocok",
            RepairCategory.Slideshow => "• Mode Windows: Slideshow\n• Reload LockApp terverifikasi",
            _ => "• Mode Windows: Spotlight\n• Aset Spotlight tersedia: " +
                 ((_status?.SpotlightAssetCount ?? 0) + (_status?.SpotlightStagedCount ?? 0)) + "\n" +
                 "• Sumber gambar: " + LockScreenModeRepair.DescribeSource(
                     _status?.PreviousSource ?? LockScreenRepairSource.Unknown) +
                 " (artwork aplikasi tidak teridentifikasi)"
        });
    }

    private void RenderLog()
    {
        if (_logRows.Count == 0)
        {
            for (int index = 0; index < 8; index++)
            {
                var row = new TextBlock
                {
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 14,
                    Margin = new Thickness(0, 0, 0, 3),
                    Foreground = (Brush)FindResource("MutedTextBrush"),
                    Visibility = Visibility.Collapsed
                };
                LogList.Children.Add(row);
                _logRows.Add(row);
            }
        }

        for (int index = 0; index < _logRows.Count; index++)
        {
            bool present = index < _log.Count;
            _logRows[index].Text = present ? L(_log[index]) : string.Empty;
            _logRows[index].Visibility = present ? Visibility.Visible : Visibility.Collapsed;
        }
        // The newest line is first, so the scrollbar starts at the top after each update.
        LogScroll.ScrollToTop();
    }

    private void AppendLog(string message)
    {
        string line = DateTime.Now.ToString("HH:mm:ss") + "  " +
                      message.Replace("\r\n", "\n").Replace('\n', ' ');
        _log.Insert(0, line);
        if (_log.Count > 8) _log.RemoveRange(8, _log.Count - 8);
        _logDirty = true;
        RenderLog();
        _logDirty = false;
    }

    private void SelectCategory(RepairCategory category)
    {
        if (_selected == category) return;
        _selected = category;
        _categoryInitialized = true;
        _categorySelectedByUser = true;
        _renderedStatus = null;
        AppendLog("Kategori dipilih: " + CategoryName(category) + ".");
        if (_status is { } status) Render(status);
    }

    private void PictureCategory_Click(object sender, RoutedEventArgs e) => SelectCategory(RepairCategory.Picture);

    private void SlideshowCategory_Click(object sender, RoutedEventArgs e) => SelectCategory(RepairCategory.Slideshow);

    private void SpotlightCategory_Click(object sender, RoutedEventArgs e) => SelectCategory(RepairCategory.Spotlight);

    private async void Inspect_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
        AppendLog("Status diperiksa ulang; tidak ada yang diubah.");
    }

    private void RestartCategory_Click(object sender, RoutedEventArgs e)
    {
        _completionState.Remove(ModeForCategory(_selected));
        if (_selected == RepairCategory.Spotlight)
        {
            _spotlightResetDone = false;
            _spotlightVerified = false;
        }
        if (_selected == RepairCategory.Slideshow) _slideshowReloaded = false;
        AppendLog("Kategori " + CategoryName(_selected) + " dimulai lagi dari awal.");
        if (_status is { } status) Render(status);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => OpenWindowsSettings();

    private void UpdateSettingsFallbackVisibility()
    {
        OpenSettingsButton.Visibility = _settingsFallbackAvailable
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void AlwaysOnTop_Changed(object sender, RoutedEventArgs e) =>
        Topmost = AlwaysOnTopCheck.IsChecked == true;

    private async void StepAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RepairActionKind action }) return;
        // A background inspection may still be reading Windows. Wait for it instead of
        // dropping the click, so the step button always reacts to the first press.
        if (_refreshInFlight is { IsCompleted: false } inFlight)
        {
            try { await inFlight; }
            catch (Exception ex) when (LockScreenRepairFailurePolicy.IsHandled(ex))
            {
                AppLogger.Write("lock-screen.mode-repair-click-wait", ex);
            }
        }
        if (_busy)
        {
            AppendLog("Tunggu langkah yang sedang berjalan selesai, lalu tekan tombolnya lagi.");
            return;
        }
        // Installing the user's own Picture image is the only mutating action that may
        // resolve a blocked journal. Read-only verification remains available.
        if (BlockedByRecoveryPolicy(action)) return;
        switch (action)
        {
            case RepairActionKind.SwitchPicture:
                await SwitchModeAsync(LockScreenBackgroundMode.Picture);
                break;
            case RepairActionKind.SwitchSlideshow:
                await SwitchModeAsync(LockScreenBackgroundMode.Slideshow);
                break;
            case RepairActionKind.SwitchSpotlight:
                await SwitchModeAsync(LockScreenBackgroundMode.Spotlight);
                break;
            case RepairActionKind.PickPicture:
                await PickPictureAsync();
                break;
            case RepairActionKind.ReloadLockApp:
                await ReloadLockAppAsync();
                break;
            case RepairActionKind.SpotlightReset:
                await ResetSpotlightAsync();
                break;
            case RepairActionKind.SpotlightVerify:
                await VerifySpotlightAsync();
                break;
        }
    }

    private async Task SwitchModeAsync(LockScreenBackgroundMode target)
    {
        string name = LockScreenModeNames.Describe(target);
        (string heading, string body, string ok) = target switch
        {
            LockScreenBackgroundMode.Picture => ("Pindahkan mode ke Picture?",
                "Windows saat ini memakai mode lain dan berkas state Spotlight bisa terkunci. Aplikasi memindahkan " +
                "mode lewat flag mode Windows, lalu memeriksa hasilnya — tanpa membuka Pengaturan Windows.",
                "Jadikan Picture"),
            LockScreenBackgroundMode.Slideshow => ("Pindahkan mode ke Slideshow?",
                "Aplikasi memindahkan mode lewat flag mode Windows, lalu memeriksa apakah Windows benar-benar " +
                "memakai Slideshow. Album slide yang sudah dipilih dipakai apa adanya.",
                "Jadikan Slideshow"),
            _ => ("Kembalikan ke Spotlight?",
                "Aplikasi mengembalikan mode ke Spotlight lewat flag mode Windows, lalu memeriksa apakah Windows " +
                "sudah memakai gambar Spotlight lagi. Tahap 2 dari 2.",
                "Jadikan Spotlight")
        };
        if (!ConfirmDialog.Ask(this, heading, body +
                "\n\nGambar dan album yang ada tidak dihapus. Bila Windows menolak, tombol Pengaturan layar kunci " +
                "Windows akan muncul sebagai jalan cadangan.", ok))
            return;

        await RunAsync(() => Task.FromResult(_repair.SwitchMode(target)), outcome =>
        {
            if (!outcome.Ok)
            {
                _settingsFallbackAvailable =
                    outcome.Reason == LockScreenRepairFailureReason.WindowsRejectedModeSwitch;
                UpdateSettingsFallbackVisibility();
                return;
            }
            _settingsFallbackAvailable = false;
            UpdateSettingsFallbackVisibility();
            AppendLog("Mode Windows dipindahkan ke " + name + " (tanpa Pengaturan).");
            if (target == LockScreenBackgroundMode.Spotlight && _spotlightResetDone) _spotlightVerified = false;
        });
    }

    private async Task PickPictureAsync()
    {
        var picker = new OpenFileDialog
        {
            Title = "Pilih foto asli untuk mode Picture",
            Filter = "Gambar (JPG, PNG, BMP)|*.jpg;*.jpeg;*.png;*.bmp",
            CheckFileExists = true,
            Multiselect = false
        };
        if (picker.ShowDialog(this) != true) return;
        if (!ConfirmDialog.Ask(this, "Pasang ulang gambar Picture",
                "Aplikasi akan membuat salinan baru dari berkas ini, memeriksa hash-nya, lalu meminta Windows " +
                "memasangnya sebagai gambar Picture.\n\n" + picker.FileName +
                "\n\nBerkas asli tidak diubah. Lanjutkan?", "Pasang ulang"))
            return;

        await RunAsync(() => _repair.ReapplyPictureAsync(picker.FileName, CancellationToken.None), outcome =>
        {
            if (!outcome.Ok) return;
            _completionState.MarkDone(LockScreenBackgroundMode.Picture);
        });
    }

    private async Task ReloadLockAppAsync()
    {
        // Pressing the button again after a confirmed reload used to reach the service
        // with no LockApp left to stop and report a red failure. The lock screen is the
        // expected next step, so point at it instead of repeating the action.
        if (_slideshowReloaded && _status is { LockApp.ProcessId: null })
        {
            AppendLog("LockApp sudah diperiksa. Kunci layar sekali (Win+L), lalu kembali; status selesai muncul otomatis.");
            return;
        }
        if (!ConfirmDialog.Ask(this, "Muat ulang LockApp",
                "Hanya satu LockApp di sesi konsol ini yang akan dihentikan, setelah path dan sesi prosesnya " +
                "diperiksa. Windows membukanya lagi saat Anda menekan Win+L.\n\n" +
                "Layar tidak dikunci oleh aplikasi.", "Muat ulang"))
            return;

        await RunAsync(() => Task.FromResult(_repair.ReloadLockApp()), outcome =>
        {
            if (!outcome.Ok) return;
            _slideshowReloaded = true;
            _completionState.MarkDone(LockScreenBackgroundMode.Slideshow);
            AppendLog("Lanjutkan dengan mengunci layar sekali (Win+L) lalu kembali ke jendela ini.");
        });
    }

    private async Task ResetSpotlightAsync()
    {
        if (!ConfirmDialog.Ask(this, "Cadangkan & reset state Spotlight",
                "Pastikan mode Windows sudah Picture. Aplikasi akan memindahkan settings.dat, settings.dat.LOG1, " +
                "settings.dat.LOG2, dan roaming.lock ke cadangan ber-hash di folder data aplikasi.\n\n" +
                "Tahap 1 dari 2. Gambar, album Slideshow, aset Spotlight, dan kebijakan organisasi tidak diubah.",
                "Cadangkan & reset"))
            return;

        await RunAsync(() => Task.FromResult(_repair.ResetSpotlightSettings()), outcome =>
        {
            if (!outcome.Ok) return;
            _spotlightResetDone = true;
            _spotlightVerified = false;
            AppendLog("Tahap 1 selesai. Lanjut ke Tahap 2: kembalikan Windows ke Spotlight.");
        });
    }

    private async Task VerifySpotlightAsync()
    {
        await RunAsync(() => Task.FromResult(_repair.VerifySpotlightRestored()), outcome =>
        {
            if (!outcome.Ok) return;
            _spotlightVerified = true;
            if (_status?.Mode == LockScreenBackgroundMode.Spotlight)
                _completionState.MarkDone(LockScreenBackgroundMode.Spotlight);
        });
    }

    private async Task RunAsync(Func<Task<LockScreenRepairOutcome>> action,
        Action<LockScreenRepairOutcome>? onSuccess = null)
    {
        if (_busy) return;
        // A confirmation dialog keeps the dispatcher running, so the timer may have
        // started an inspection while the user read it. Never mutate Windows during one.
        if (_refreshInFlight is { IsCompleted: false } pending)
        {
            try { await pending; }
            catch (Exception ex) when (LockScreenRepairFailurePolicy.IsHandled(ex))
            {
                AppLogger.Write("lock-screen.mode-repair-wait", ex);
            }
        }
        if (_busy) return;
        _busy = true;
        try
        {
            LockScreenRepairOutcome outcome = await LockScreenRepairActionRunner.RunAsync(action);
            ResultMessage = L(outcome.Message);
            AppendLog(LockScreenRepairLogText.For(outcome.Ok, outcome.Reason) + outcome.Message);
            if (outcome.Ok) onSuccess?.Invoke(outcome);
        }
        catch (Exception ex) when (LockScreenRepairFailurePolicy.IsHandled(ex))
        {
            AppLogger.Write("lock-screen.mode-repair", ex);
            ResultMessage = L("Perbaikan belum berhasil: " + ex.Message);
            AppendLog(ResultMessage!);
        }
        finally
        {
            _busy = false;
            // The callback may have changed stage/done state without changing the status
            // record, and AppendLog already consumed _logDirty. Invalidate the cache so the
            // next refresh always rebuilds the guide (for example stage 1 to stage 2).
            _renderedStatus = null;
            _renderedStepsKey = null;
            await RefreshAsync();
        }
    }

    private bool BlockedByRecoveryPolicy(RepairActionKind action)
    {
        if (ActionAllowed(action)) return false;
        bool policyStatusReadable = _status?.PolicyStatusReadable != false;
        bool managed = _status?.ManagedByPolicy == true && policyStatusReadable;
        AppendLog(!policyStatusReadable
            ? "Status kebijakan Windows belum dapat dipastikan, jadi aplikasi tidak mengubah gambar atau mode."
            : managed
                ? "Layar kunci dikelola organisasi, jadi aplikasi tidak mengubah gambar atau mode."
                : _recoveryState == LockScreenRepairRecoveryState.Blocked
                ? "Pemulihan masih terblokir. Pilih Picture dan pasang foto milik Anda terlebih dahulu."
                : "Ada transaksi gambar yang belum selesai. Selesaikan lewat Kembalikan gambar semula dulu.");
        return true;
    }

    /// <summary>
    /// Single gate shared by the step button state and the click handler, so a button
    /// can never look enabled while its action is refused (or the reverse).
    /// </summary>
    private bool ActionAllowed(RepairActionKind action)
    {
        bool policyStatusReadable = _status?.PolicyStatusReadable != false;
        bool managed = _status?.ManagedByPolicy == true && policyStatusReadable;
        bool policyBlocksMutation = managed || !policyStatusReadable;
        return action switch
        {
            RepairActionKind.SpotlightVerify =>
                LockScreenRepairRecoveryPolicy.AllowsVerification(_recoveryState),
            RepairActionKind.SwitchPicture =>
                LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    _recoveryState, LockScreenBackgroundMode.Picture, policyBlocksMutation),
            RepairActionKind.SwitchSlideshow =>
                LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    _recoveryState, LockScreenBackgroundMode.Slideshow, policyBlocksMutation),
            RepairActionKind.SwitchSpotlight =>
                LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    _recoveryState, LockScreenBackgroundMode.Spotlight, policyBlocksMutation),
            RepairActionKind.SpotlightReset =>
                LockScreenRepairRecoveryPolicy.AllowsStageOnePrep(_recoveryState, policyBlocksMutation),
            RepairActionKind.PickPicture =>
                LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                    _recoveryState, isPictureRecoveryPath: _selected == RepairCategory.Picture,
                    policyBlocksMutation),
            _ => LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                _recoveryState, isPictureRecoveryPath: false, policyBlocksMutation)
        };
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); }
        catch (InvalidOperationException) { }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.System && e.SystemKey == Key.F4 &&
                 (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
        {
            // WindowStyle=None hides the title bar, so make the standard close gesture explicit.
            Close();
            e.Handled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static void OpenWindowsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:lockscreen") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLogger.Write("lock-screen.mode-repair-settings", ex);
        }
    }
}
