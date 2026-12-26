using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

/// <summary>Simulates taskbar-sensitive shortcuts, a panel click, and cleanup.</summary>
internal static class InteractionChecks
{
    private const ushort VkEscape = 0x1B;
    private const ushort VkTab = 0x09;
    private const ushort VkD = 0x44;
    private const ushort VkS = 0x53;
    private const ushort VkLWin = 0x5B;
    private const ushort VkRWin = 0x5C;
    private const ushort VkOemComma = 0xBC;
    private static readonly ushort[] ModifierKeys =
    [
        VkLWin, VkRWin, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5 // Win, Shift, Ctrl, Alt (kiri dan kanan)
    ];
    // Shell flyouts (Search, Task View, Start) can be slow on their first open
    // while Explorer spins up the UI; allow enough time for the panel to repaint.
    private static readonly TimeSpan RecoveryTimeout = TimeSpan.FromSeconds(5);

    static InteractionChecks()
    {
        // Last-resort safety net: never let a synthetic modifier stay logically down
        // if the harness exits through an unexpected path.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ReleaseHeldKeysNow();
    }
    private const string InputDeniedMessage =
        "Input simulasi ditolak; pastikan jendela uji aktif dan desktop tidak terkunci.";

    /// <summary>Runs keyboard shortcut and click checks for one attached scenario.</summary>
    /// <param name="scenario">Scenario label.</param>
    /// <param name="panel">Panel harness with active windows.</param>
    /// <param name="hosts">Taskbar hosts whose panel windows must survive the checks.</param>
    /// <param name="outputDirectory">Report folder for screenshots.</param>
    /// <returns>Check entries for the interaction sequence.</returns>
    internal static async Task<IReadOnlyList<CheckEntry>> RunAsync(
        string scenario,
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> hosts,
        string outputDirectory)
    {
        var entries = new List<CheckEntry>();
        IReadOnlyList<PanelWindow> initialWindows = panel.FindPanelWindows(hosts);
        var expectedHandles = initialWindows
            .Where(window => NativeMethods.IsWindowDisplayed(window.Handle))
            .Select(window => window.Host)
            .Where(handle => hosts.Any(host => host.Handle == handle))
            .ToHashSet();
        List<TaskbarHostInfo> expectedHosts = hosts.Where(host => expectedHandles.Contains(host.Handle)).ToList();
        if (expectedHosts.Count == 0)
        {
            entries.Add(new CheckEntry(scenario, "Interaksi keyboard", CheckStatus.Skipped,
                "Panel tidak terlihat sebelum interaksi."));
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Skipped,
                "Tidak ada panel untuk diklik"));
            return entries;
        }

        // Never start interaction checks on top of a stale Aero Peek layer:
        // every click and visibility check afterwards would judge the wrong desktop.
        if (NativeMethods.FindLivePreviewWindow() != IntPtr.Zero)
        {
            (bool initialRecovered, string initialRecovery) = await TryRecoverPeekAsyncWithTrace();
            if (!initialRecovered)
            {
                entries.Add(new CheckEntry(scenario, "Desktop bersih", CheckStatus.NeedsReview,
                    $"Peek masih aktif sebelum interaksi dimulai: {NativeMethods.DescribePeekState()}; " +
                    $"langkah pemulihan: {initialRecovery}; interaksi dilewati dan skenario dilanjutkan."));
                entries.Add(new CheckEntry(scenario, "Interaksi keyboard", CheckStatus.Skipped,
                    "Interaksi dilewati karena desktop masih dalam keadaan Peek."));
                entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Skipped,
                    "Interaksi dilewati karena desktop masih dalam keadaan Peek."));
                return entries;
            }
        }

        // Catch flicker directly: poll panel visibility for three seconds before any input.
        entries.AddRange(await WatchPanelStabilityAsync(scenario, panel, expectedHosts));
        if (PanelIntentionallyHidden(panel, expectedHosts))
        {
            entries.Add(new CheckEntry(scenario, "Interaksi keyboard", CheckStatus.NeedsReview,
                "Panel disembunyikan karena taskbar penuh; interaksi keyboard dilewati."));
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.NeedsReview,
                "Panel disembunyikan karena taskbar penuh; klik panel dilewati."));
            return entries;
        }

        bool cursorSaved = NativeMethods.GetCursorPosition(out int savedX, out int savedY);
        bool desktopShownByHarness = false;
        bool inputDenied = false;
        bool abortRemaining = false;
        bool denialRecorded = false;
        string stopReason = "";
        bool CanContinue() => !inputDenied && !abortRemaining;
        bool Track(bool accepted)
        {
            if (accepted) return true;
            inputDenied = true;
            if (string.IsNullOrEmpty(stopReason))
                stopReason = $"input simulasi ditolak ({NativeMethods.DescribeInputEnvironment()}; " +
                    $"{NativeMethods.DescribePeekState()})";
            if (!denialRecorded)
            {
                entries.Add(new CheckEntry(scenario, "Input simulasi", CheckStatus.Fail,
                    $"{InputDeniedMessage} {NativeMethods.DescribeInputEnvironment()}; {NativeMethods.DescribePeekState()}."));
                denialRecorded = true;
            }
            return false;
        }

        Rect screenBounds = NativeMethods.GetVirtualScreenBounds();
        try
        {
            if (CanContinue() && Track(await SendShortcutAsync(VkLWin, VkD)))
            {
                desktopShownByHarness = true;
                await Task.Delay(700);
                StepResult step = await WaitForStablePanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "win-d-buka", screenBounds, outputDirectory,
                    "Win+D membuka desktop; panel harus tetap terlihat bersama taskbar");
                entries.Add(new CheckEntry(scenario, "Win+D buka", step.Visible ? CheckStatus.Pass : CheckStatus.Fail,
                    step.Visible
                        ? $"Panel tetap terlihat dan berada di dalam host dalam {FormatSeconds(step.ElapsedMs)} dtk."
                        : $"Panel tidak kembali dalam {FormatSeconds(step.ElapsedMs)} dtk: {step.Reason}"));
            }

            if (CanContinue() && Track(await SendShortcutAsync(VkLWin, VkD)))
            {
                desktopShownByHarness = false;
                await Task.Delay(500);
                StepResult step = await WaitForStablePanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "win-d-tutup", screenBounds, outputDirectory,
                    "Win+D menutup desktop; panel kembali ke posisi semula");
                entries.Add(new CheckEntry(scenario, "Win+D tutup", step.Visible ? CheckStatus.Pass : CheckStatus.Fail,
                    step.Visible
                        ? $"Panel kembali terlihat dalam {FormatSeconds(step.ElapsedMs)} dtk."
                        : $"Panel tidak kembali dalam {FormatSeconds(step.ElapsedMs)} dtk: {step.Reason}"));
            }

            void Abort(string reason)
            {
                if (string.IsNullOrEmpty(stopReason)) stopReason = reason;
                abortRemaining = true;
            }

            if (CanContinue())
            {
                await RunFlyoutCheckAsync(entries, scenario, panel, expectedHosts, screenBounds,
                    outputDirectory, "Win+S dan Esc", "Search", () => SendShortcutAsync(VkLWin, VkS),
                    "search", "Win+S membuka Search; panel taskbar tidak terpotong", Track, Abort);
            }

            if (CanContinue())
            {
                await RunFlyoutCheckAsync(entries, scenario, panel, expectedHosts, screenBounds,
                    outputDirectory, "Win+Tab dan Esc", "Task View", () => SendShortcutAsync(VkLWin, VkTab),
                    "task-view", "Win+Tab membuka Task View; panel taskbar tidak terpotong", Track, Abort);
            }

            if (CanContinue())
            {
                await RunFlyoutCheckAsync(entries, scenario, panel, expectedHosts, screenBounds,
                    outputDirectory, "Tombol Start dan Esc", "Start", () => SendKeyPressAsync(VkLWin),
                    "start", "Tombol Start terbuka; panel taskbar tidak terpotong", Track, Abort);
            }

            if (CanContinue())
            {
                await SystrayCheckAsync(
                    entries, scenario, panel, expectedHosts, screenBounds, outputDirectory, Track, Abort);
            }

            bool hiddenForFullTaskbar = PanelIntentionallyHidden(panel, expectedHosts);
            if (CanContinue() && hiddenForFullTaskbar)
            {
                entries.Add(new CheckEntry(scenario, "Peek (Win+,)", CheckStatus.NeedsReview,
                    "Panel disembunyikan karena taskbar penuh; Peek tidak diuji terhadap panel."));
            }

            if (CanContinue() && !hiddenForFullTaskbar)
            {
                string beforePeekState = NativeMethods.DescribePeekState();
                bool peekPreexisting = beforePeekState != "Peek tidak aktif";
                bool winDown = NativeMethods.SendKey(VkLWin, keyDown: true, out int winDownError);
                await Task.Delay(60);
                bool commaDown = NativeMethods.SendKey(VkOemComma, keyDown: true, out int commaDownError);
                if (Track(winDown && commaDown))
                {
                    bool peekActive = await WaitForPeekStartAsync(TimeSpan.FromMilliseconds(1000));
                    string heldState = NativeMethods.DescribePeekState();
                    StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout, peekActive);
                    AddScreenshot(entries, scenario, "peek", screenBounds, outputDirectory,
                        "Peek (Win+,) ditahan; panel taskbar tetap rapi");
                    bool commaReleased = NativeMethods.SendKey(VkOemComma, keyDown: false, out int commaUpError);
                    await Task.Delay(120);
                    bool winReleased = NativeMethods.SendKey(VkLWin, keyDown: false, out int winUpError);
                    bool modifiersReleased = await ReleaseModifiersAsync();
                    Track(commaReleased && winReleased && modifiersReleased);
                    string afterReleaseState = NativeMethods.DescribePeekState();
                    string afterReleaseKeys = NativeMethods.DescribeKeyStates();
                    if (peekActive && NativeMethods.FindLivePreviewWindow() != IntPtr.Zero)
                    {
                        AddScreenshot(entries, scenario, "peek-dilepas", screenBounds, outputDirectory,
                            "Win+, dilepas; jendela LivePreview masih aktif");
                    }
                    bool endedNaturally = await WaitForPeekEndAsync(TimeSpan.FromSeconds(2));
                    string afterWaitState = NativeMethods.DescribePeekState();
                    string recoveryTrace = "tidak diperlukan";
                    bool peekEnded = endedNaturally;
                    if (!peekEnded)
                    {
                        (bool recovered, string traceText) = await TryRecoverPeekAsyncWithTrace();
                        peekEnded = recovered;
                        recoveryTrace = traceText;
                    }
                    string afterRecoveryState = NativeMethods.DescribePeekState();
                    if (!peekEnded)
                    {
                        AddScreenshot(entries, scenario, "peek-masih-aktif", screenBounds, outputDirectory,
                            "Peek masih aktif setelah pemulihan; desktop diambil untuk bukti");
                    }
                    await Task.Delay(400);
                    StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                    string trace = $"Sebelum Win+,: {beforePeekState}; " +
                        $"Urutan input: winDown={FormatInput(winDown, winDownError)}, " +
                        $"commaDown={FormatInput(commaDown, commaDownError)}, " +
                        $"commaUp={FormatInput(commaReleased, commaUpError)}, " +
                        $"winUp={FormatInput(winReleased, winUpError)}, " +
                        $"rilisModifier={(modifiersReleased ? "berhasil" : "gagal")}; " +
                        $"tombol ditekan setelah lepas: {afterReleaseKeys}; " +
                        $"saat ditahan: {heldState}; " +
                        $"segera setelah lepas: {afterReleaseState}; " +
                        $"setelah tunggu 2 dtk: {afterWaitState}; " +
                        $"berakhir alami={(endedNaturally ? "ya" : "tidak")}; " +
                        $"langkah pemulihan: {recoveryTrace}; " +
                        $"setelah pemulihan: {afterRecoveryState}.";
                    if (!peekEnded)
                    {
                        entries.Add(new CheckEntry(scenario, "Peek (Win+,)", CheckStatus.NeedsReview,
                            $"Peek masih aktif setelah pemulihan; pemeriksaan dilanjutkan. " +
                            $"Keadaan: {NativeMethods.DescribePeekState()}; " +
                            $"{DescribeFailure(during, after, "Peek", "dilepas")}; {trace}"));
                    }
                    else if (peekPreexisting)
                    {
                        entries.Add(new CheckEntry(scenario, "Peek (Win+,)", CheckStatus.NeedsReview,
                            $"Jendela LivePreview sudah aktif sebelum Win+, dikirim; tidak dapat dipastikan " +
                            $"bahwa Win+, memicu Peek; saat ditahan: {(during.Visible ? "panel terlihat" : during.Reason)}; " +
                            $"setelah dilepas: {(after.Visible ? "panel terlihat kembali" : after.Reason)}; {trace}"));
                    }
                    else if (!peekActive)
                    {
                        entries.Add(new CheckEntry(scenario, "Peek (Win+,)", CheckStatus.NeedsReview,
                            $"Jendela Peek (LivePreview) tidak terdeteksi saat Win+, ditahan; " +
                            $"saat Peek: {(during.Visible ? "panel terlihat" : during.Reason)}; " +
                            $"setelah dilepas: {(after.Visible ? "panel terlihat kembali" : after.Reason)}."));
                    }
                    else if (!endedNaturally)
                    {
                        entries.Add(new CheckEntry(scenario, "Peek (Win+,)", CheckStatus.NeedsReview,
                            $"Peek terdeteksi aktif, tetapi tetap aktif setelah Win+, dilepas; " +
                            $"dipulihkan paksa ({recoveryTrace}) agar pemeriksaan berikutnya dapat berjalan. " +
                            $"Hasil Peek tidak diverifikasi; saat Peek: {(during.Visible ? "panel terlihat" : during.Reason)}; " +
                            $"setelah dipulihkan: {(after.Visible ? "panel terlihat kembali" : after.Reason)}; {trace}"));
                    }
                    else
                    {
                        bool ok = during.Visible && after.Visible;
                        entries.Add(new CheckEntry(scenario, "Peek (Win+,)", ok ? CheckStatus.Pass : CheckStatus.Fail,
                            ok
                                ? $"Peek terdeteksi aktif; panel terlihat selama Peek dan tetap terlihat setelah dilepas."
                                : $"{DescribeFailure(during, after, "Peek", "dilepas")}; {trace}"));
                    }
                }
            }

            if (CanContinue() && PanelIntentionallyHidden(panel, expectedHosts))
            {
                entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.NeedsReview,
                    "Panel disembunyikan karena taskbar penuh; klik tidak diuji."));
            }

            if (CanContinue() && !PanelIntentionallyHidden(panel, expectedHosts))
            {
                bool clickInputAccepted = await ClickCheckAsync(
                    entries, scenario, panel, expectedHosts, outputDirectory);
                if (clickInputAccepted)
                {
                    entries.Add(new CheckEntry(scenario, "Input simulasi", CheckStatus.Pass,
                        "Semua input simulasi diterima."));
                }
                else
                {
                    Track(false);
                    abortRemaining = true;
                    if (string.IsNullOrEmpty(stopReason)) stopReason = "klik panel ditolak";
                }
            }
        }
        finally
        {
            await ReleaseInputAsync();
            if (NativeMethods.FindLivePreviewWindow() != IntPtr.Zero)
                await TryRecoverPeekAsync();
            if (desktopShownByHarness)
            {
                await SendShortcutAsync(VkLWin, VkD);
                await Task.Delay(300);
                await ReleaseInputAsync();
            }
            if (cursorSaved) NativeMethods.SetCursorPosition(savedX, savedY);
        }
        if (inputDenied || abortRemaining)
        {
            string reason = string.IsNullOrEmpty(stopReason)
                ? "input simulasi ditolak atau desktop belum pulih" : stopReason;
            foreach (string name in RemainingCheckNames)
            {
                if (entries.Any(entry => entry.Name == name)) continue;
                entries.Add(new CheckEntry(scenario, name, CheckStatus.Skipped,
                    $"Dilewati karena {reason}."));
            }
        }
        return entries;
    }

    private static readonly string[] RemainingCheckNames =
    [
        "Win+D buka", "Win+D tutup", "Win+S dan Esc", "Win+Tab dan Esc", "Tombol Start dan Esc",
        "Systray terbuka", "Systray dan panel", "Systray dan Esc", "Peek (Win+,)",
        "Klik panel membuka Detail"
    ];

    /// <summary>Waits until the Aero Peek preview window appears.</summary>
    /// <param name="timeout">Maximum wait time.</param>
    /// <returns>True when Peek is active.</returns>
    private static async Task<bool> WaitForPeekStartAsync(TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (NativeMethods.FindLivePreviewWindow() == IntPtr.Zero)
        {
            if (stopwatch.Elapsed >= timeout) return false;
            await Task.Delay(60);
        }
        return true;
    }

    /// <summary>Waits until the Aero Peek preview window disappears.</summary>
    /// <param name="timeout">Maximum wait time.</param>
    /// <returns>True when Peek is no longer active.</returns>
    private static async Task<bool> WaitForPeekEndAsync(TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (NativeMethods.FindLivePreviewWindow() != IntPtr.Zero)
        {
            if (stopwatch.Elapsed >= timeout) return false;
            await Task.Delay(80);
        }
        return true;
    }

    /// <summary>Attempts safe recovery steps when Aero Peek remains active after the keys were released.</summary>
    /// <returns>True when the desktop is no longer covered by Aero Peek.</returns>
    internal static async Task<bool> TryRecoverPeekAsync()
    {
        (bool recovered, _) = await TryRecoverPeekAsyncWithTrace();
        return recovered;
    }

    /// <summary>Attempts safe recovery steps when Aero Peek remains active after the keys were released.</summary>
    /// <returns>Whether the desktop recovered, and the step-by-step result text for the report.</returns>
    internal static async Task<(bool Recovered, string Trace)> TryRecoverPeekAsyncWithTrace()
    {
        var steps = new List<string>();
        if (NativeMethods.FindLivePreviewWindow() == IntPtr.Zero)
            return (true, "tidak perlu");
        await ReleaseModifiersAsync();
        steps.Add("lepasModifier");
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(700)))
            return (true, FinishRecovery(steps, true));
        bool escapeSent = await SendEscapeAsync();
        steps.Add($"Esc={(escapeSent ? "dikirim" : "ditolak")}");
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(800)))
            return (true, FinishRecovery(steps, true));
        // Double Escape covers shell flyouts that swallow the first press.
        bool escapeAgain = await SendEscapeAsync();
        steps.Add($"EscKedua={(escapeAgain ? "dikirim" : "ditolak")}");
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(800)))
            return (true, FinishRecovery(steps, true));
        // Clicking a free spot on the desktop is the documented manual way to dismiss Peek.
        Rect screen = NativeMethods.GetVirtualScreenBounds();
        if (!screen.IsEmpty && screen.Width > 0 && screen.Height > 0)
        {
            int desktopX = (int)Math.Round(screen.Left + screen.Width * 0.5);
            int desktopY = (int)Math.Round(screen.Top + screen.Height * 0.5);
            NativeMethods.MouseClickResult desktopClick = await NativeMethods.SendLeftClickAtAsync(desktopX, desktopY);
            steps.Add($"klikDesktop=({desktopX},{desktopY}) " +
                (desktopClick.Accepted ? "dikirim" : $"ditolak(kode {desktopClick.Error})"));
            await Task.Delay(350);
        }
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(1000)))
            return (true, FinishRecovery(steps, true));
        if (NativeMethods.GetCursorPosition(out int cursorX, out int cursorY))
        {
            // Moving the pointer is documented to dismiss Aero Peek; avoid clicking.
            int nudgeX = cursorX < 50 ? cursorX + 2 : cursorX - 2;
            NativeMethods.SetCursorPosition(nudgeX, cursorY);
            await Task.Delay(80);
            NativeMethods.SetCursorPosition(cursorX, cursorY);
            steps.Add("geserKursor");
        }
        else steps.Add("kursor=tidak terbaca");
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(800)))
            return (true, FinishRecovery(steps, true));
        // A stuck shell Peek state often clears after a fresh Windows-key tap.
        bool winTapDown = NativeMethods.SendKey(VkLWin, keyDown: true);
        await Task.Delay(60);
        bool winTapUp = NativeMethods.SendKey(VkLWin, keyDown: false);
        steps.Add($"tapWin={(winTapDown && winTapUp ? "dikirim" : "ditolak")}");
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(1000)))
            return (true, FinishRecovery(steps, true));
        // Close the Start menu if the tap above opened it.
        bool escapeAfterTap = await SendEscapeAsync();
        steps.Add($"EscSetelahTapWin={(escapeAfterTap ? "dikirim" : "ditolak")}");
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(800)))
            return (true, FinishRecovery(steps, true));
        // Repeat the shortcut in case the shell missed the earlier release.
        bool againWinDown = NativeMethods.SendKey(VkLWin, keyDown: true);
        await Task.Delay(60);
        bool againCommaDown = NativeMethods.SendKey(VkOemComma, keyDown: true);
        await Task.Delay(60);
        bool againCommaUp = NativeMethods.SendKey(VkOemComma, keyDown: false);
        await Task.Delay(60);
        bool againWinUp = NativeMethods.SendKey(VkLWin, keyDown: false);
        await ReleaseModifiersAsync();
        bool againAccepted = againWinDown && againCommaDown && againCommaUp && againWinUp;
        steps.Add($"Win+commaUlang={(againAccepted ? "dikirim" : "ditolak")}");
        if (await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(1000)))
            return (true, FinishRecovery(steps, true));
        // Last resort: ask the preview window to close, matching DWM's own
        // deactivation path. This never writes settings or files.
        IntPtr preview = NativeMethods.FindLivePreviewWindow();
        int closeError = 0;
        bool closeQueued = preview != IntPtr.Zero &&
            NativeMethods.TryClosePeekWindow(preview, out closeError);
        steps.Add(closeQueued
            ? $"WM_CLOSE(hwnd=0x{preview.ToInt64():X})"
            : $"WM_CLOSE(gagal kode {closeError})");
        bool closed = await WaitForPeekEndAsync(TimeSpan.FromMilliseconds(1200));
        if (!closed)
        {
            await Task.Delay(300);
            closed = NativeMethods.FindLivePreviewWindow() == IntPtr.Zero;
            steps.Add($"cekUlang={(closed ? "bersih" : "masihAktif")}");
        }
        return (closed, FinishRecovery(steps, closed));
    }

    private static string FinishRecovery(List<string> steps, bool ended)
    {
        steps.Add(ended ? "berhasil" : "gagal");
        return string.Join(", ", steps);
    }

    /// <summary>Releases every synthetic key immediately; safe from ProcessExit handlers.</summary>
    internal static void ReleaseHeldKeysNow()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            NativeMethods.SendKey(VkOemComma, keyDown: false);
            foreach (ushort vk in ModifierKeys) NativeMethods.SendKey(vk, keyDown: false);
            if (!ModifierKeys.Any(NativeMethods.IsKeyDown) && !NativeMethods.IsKeyDown(VkOemComma)) return;
            Thread.Sleep(60);
        }
    }

    private static async Task<bool> ReleaseModifiersAsync()
    {
        // A shell flyout can swallow the key-up for Win. Send explicit releases
        // with gaps, then verify through GetAsyncKeyState and retry until clear.
        for (int attempt = 0; attempt < 6; attempt++)
        {
            NativeMethods.SendKey(VkOemComma, keyDown: false);
            foreach (ushort vk in ModifierKeys) NativeMethods.SendKey(vk, keyDown: false);
            await Task.Delay(120);
            if (!ModifierKeys.Any(NativeMethods.IsKeyDown) && !NativeMethods.IsKeyDown(VkOemComma)) return true;
        }
        return false;
    }

    private static async Task ReleaseInputAsync()
    {
        NativeMethods.SendKey(VkOemComma, keyDown: false);
        await Task.Delay(120);
        await ReleaseModifiersAsync();
        NativeMethods.SendKey(VkEscape, keyDown: false);
        NativeMethods.SendKey(VkEscape, keyDown: true);
        await Task.Delay(40);
        NativeMethods.SendKey(VkEscape, keyDown: false);
        await Task.Delay(120);
        await ReleaseModifiersAsync();
    }

    private static async Task<bool> SendShortcutAsync(ushort modifier, ushort key)
    {
        bool accepted = NativeMethods.SendKey(modifier, keyDown: true);
        await Task.Delay(60);
        accepted &= NativeMethods.SendKey(key, keyDown: true);
        await Task.Delay(60);
        accepted &= NativeMethods.SendKey(key, keyDown: false);
        await Task.Delay(60);
        accepted &= NativeMethods.SendKey(modifier, keyDown: false);
        await Task.Delay(80);
        return accepted && await ReleaseModifiersAsync();
    }

    private static async Task<bool> SendKeyPressAsync(ushort vk)
    {
        bool accepted = NativeMethods.SendKey(vk, keyDown: true);
        await Task.Delay(60);
        accepted &= NativeMethods.SendKey(vk, keyDown: false);
        await Task.Delay(80);
        return accepted && await ReleaseModifiersAsync();
    }

    private static async Task<bool> SendEscapeAsync()
    {
        NativeMethods.SendKey(VkEscape, keyDown: true);
        await Task.Delay(40);
        bool accepted = NativeMethods.SendKey(VkEscape, keyDown: false);
        await Task.Delay(120);
        return accepted && await ReleaseModifiersAsync();
    }

    private static async Task<bool> ClickCheckAsync(
        List<CheckEntry> entries,
        string scenario,
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts,
        string outputDirectory)
    {
        IReadOnlyList<PanelWindow> windows = panel.FindPanelWindows(expectedHosts);
        PanelWindow? target = null;
        TaskbarHostInfo? targetHost = null;
        foreach (TaskbarHostInfo host in expectedHosts.OrderBy(host => host.IsPrimary ? 0 : 1))
        {
            target = windows.FirstOrDefault(window =>
                window.Host == host.Handle && NativeMethods.IsWindowDisplayed(window.Handle));
            if (target is not null)
            {
                targetHost = host;
                break;
            }
        }
        if (target is null || targetHost is null)
        {
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Skipped,
                "Tidak ada panel untuk diklik"));
            return true;
        }

        bool saved = NativeMethods.GetCursorPosition(out int savedX, out int savedY);
        IntPtr foregroundBefore = NativeMethods.GetForegroundWindowHandle();
        int countBefore = panel.OpenDetailCount;
        int centerX = (int)Math.Round(target.Bounds.Left + target.Bounds.Width / 2);
        int centerY = (int)Math.Round(target.Bounds.Top + target.Bounds.Height / 2);
        NativeMethods.MouseClickResult clickResult = default;
        bool visible = false;
        bool focusOk = false;
        bool pointHit = false;
        try
        {
            // Let a covered or just-restored panel settle before clicking: the
            // owned popup is hit-tested at this exact point by WPF input.
            Stopwatch settle = Stopwatch.StartNew();
            while (settle.Elapsed < TimeSpan.FromSeconds(2))
            {
                if (NativeMethods.IsWindowAtPoint(target.Handle, centerX, centerY))
                {
                    pointHit = true;
                    break;
                }
                await Task.Delay(60);
            }
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (NativeMethods.IsWindowAtPoint(target.Handle, centerX, centerY)) pointHit = true;
                clickResult = await NativeMethods.SendLeftClickAtAsync(centerX, centerY);
                if (!clickResult.Accepted) break;
                Stopwatch clicked = Stopwatch.StartNew();
                while (clicked.Elapsed < TimeSpan.FromMilliseconds(attempt == 0 ? 800 : 600) &&
                    panel.OpenDetailCount == countBefore)
                {
                    await Task.Delay(50);
                }
                if (panel.OpenDetailCount > countBefore) break;
                if (!NativeMethods.IsWindowAtPoint(target.Handle, centerX, centerY)) pointHit = false;
            }
            await Task.Delay(200);
            visible = CheckVisibleInside(panel, [targetHost]).Visible;
            focusOk = NativeMethods.GetForegroundWindowHandle() == foregroundBefore;
        }
        finally
        {
            if (saved) NativeMethods.SetCursorPosition(savedX, savedY);
        }

        bool countOk = panel.OpenDetailCount == countBefore + 1;
        Rect hostBounds = NativeMethods.TryGetWindowRect(targetHost.Handle, out Rect current)
            ? current
            : targetHost.Bounds;
        AddScreenshot(entries, scenario, "klik-panel", hostBounds, outputDirectory,
            "Klik panel; detail harus terbuka dan panel tidak merebut fokus");

        if (!clickResult.Accepted)
        {
            string cursorDetail = clickResult.CursorLanded
                ? $"kursor mendarat di ({clickResult.ActualX},{clickResult.ActualY})"
                : $"kursor mendarat di ({clickResult.ActualX},{clickResult.ActualY}), bukan ({centerX},{centerY})";
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Fail,
                $"Klik panel ditolak: SendInput mouse gagal di ({centerX},{centerY}) " +
                $"(kode {clickResult.Error}; {cursorDetail}); " +
                $"jendela di titik: {NativeMethods.DescribeWindowAt(centerX, centerY)}; " +
                $"{NativeMethods.DescribeInputEnvironment()}; {NativeMethods.DescribePeekState()}; " +
                $"renderer: {panel.DescribeRendererState()}; " +
                $"diagnostik panel: {panel.RecentDiagnostics(10)}."));
            return false;
        }
        if (countOk && visible && focusOk)
        {
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Pass,
                "Klik panel memanggil Detail tepat satu kali, panel tetap terlihat, dan fokus tidak berpindah."));
            return true;
        }
        var problems = new List<string>();
        if (!countOk) problems.Add($"callback Detail dipanggil {panel.OpenDetailCount - countBefore} kali");
        if (!visible) problems.Add("panel tidak terlihat setelah klik");
        if (!focusOk) problems.Add("fokus jendela depan berpindah");
        if (!countOk)
        {
            problems.Add($"titik klik {(pointHit ? "menghantam panel" : "tidak menghantam panel")}; " +
                $"jendela di ({centerX},{centerY}): {NativeMethods.DescribeWindowAt(centerX, centerY)}; " +
                $"handle panel 0x{target.Handle.ToInt64():X}; " +
                $"renderer: {panel.DescribeRendererState()}; " +
                $"diagnostik panel: {panel.RecentDiagnostics(10)}");
        }
        entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Fail,
            string.Join("; ", problems)));
        return true;
    }

    private static async Task SystrayCheckAsync(
        List<CheckEntry> entries,
        string scenario,
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts,
        Rect screenBounds,
        string outputDirectory,
        Func<bool, bool> track,
        Action<string> abort)
    {
        TaskbarHostInfo? host = expectedHosts
            .OrderBy(candidate => candidate.IsPrimary ? 0 : 1)
            .FirstOrDefault();
        if (host is null) return;

        AutomationElement? button = FindSystrayOverflowButton(host);
        if (button is null)
        {
            entries.Add(new CheckEntry(scenario, "Systray terbuka", CheckStatus.NeedsReview,
                "Tombol ikon tersembunyi tidak ditemukan lewat UI Automation; " +
                "mungkin tidak ada ikon tersembunyi atau tata letak taskbar berbeda."));
            return;
        }

        Rect buttonBounds = button.Current.BoundingRectangle;
        if (buttonBounds.IsEmpty || buttonBounds.Width < 1 || buttonBounds.Height < 1)
        {
            entries.Add(new CheckEntry(scenario, "Systray terbuka", CheckStatus.NeedsReview,
                "Tombol ikon tersembunyi ditemukan tetapi kotak layarnya kosong."));
            return;
        }

        int clickX = (int)Math.Round(buttonBounds.Left + buttonBounds.Width / 2);
        int clickY = (int)Math.Round(buttonBounds.Top + buttonBounds.Height / 2);
        bool saved = NativeMethods.GetCursorPosition(out int savedX, out int savedY);
        NativeMethods.MouseClickResult clickResult = default;
        bool flyoutOpened = false;
        StepResult during = default;
        try
        {
            for (int attempt = 0; attempt < 2 && !flyoutOpened; attempt++)
            {
                clickResult = await NativeMethods.SendLeftClickAtAsync(clickX, clickY);
                if (!clickResult.Accepted) break;
                flyoutOpened = await WaitForOverflowWindowAsync(host.ProcessId, true,
                    attempt == 0 ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(2));
                await Task.Delay(250);
                if (flyoutOpened)
                    flyoutOpened = await WaitForOverflowWindowAsync(host.ProcessId, true, TimeSpan.FromMilliseconds(100));
                if (flyoutOpened)
                    during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                else if (attempt == 0)
                    await Task.Delay(200);
            }
        }
        finally
        {
            if (saved) NativeMethods.SetCursorPosition(savedX, savedY);
        }

        if (!track(clickResult.Accepted)) return;
        if (!flyoutOpened)
        {
            AddScreenshot(entries, scenario, "systray-tidak-terbuka", screenBounds, outputDirectory,
                "Klik tombol ikon tersembunyi; flyout systray tidak terdeteksi");
            entries.Add(new CheckEntry(scenario, "Systray terbuka", CheckStatus.Fail,
                $"Tombol ikon tersembunyi diklik di ({clickX},{clickY}), tetapi flyout systray tidak terdeteksi " +
                $"dalam 4 dtk. Jendela di titik klik: {NativeMethods.DescribeWindowAt(clickX, clickY)}."));
            return;
        }

        AddScreenshot(entries, scenario, "systray-buka", screenBounds, outputDirectory,
            "Systray terbuka (ikon tersembunyi); panel taskbar tetap rapi dan tidak tertutup");
        entries.Add(new CheckEntry(scenario, "Systray terbuka", CheckStatus.Pass,
            "Klik tombol ikon tersembunyi membuka flyout systray."));
        entries.Add(new CheckEntry(scenario, "Systray dan panel",
            during.Visible ? CheckStatus.Pass : CheckStatus.Fail,
            during.Visible
                ? "Panel tetap terlihat selama flyout systray terbuka."
                : $"Panel tidak tampil selama flyout systray terbuka: {during.Reason}"));

        bool escapeAccepted = await SendEscapeAsync();
        bool flyoutClosed = escapeAccepted &&
            await WaitForOverflowWindowAsync(host.ProcessId, false, TimeSpan.FromSeconds(2));
        if (!flyoutClosed && escapeAccepted)
        {
            escapeAccepted = await SendEscapeAsync();
            flyoutClosed = escapeAccepted &&
                await WaitForOverflowWindowAsync(host.ProcessId, false, TimeSpan.FromSeconds(1));
        }
        await Task.Delay(150);
        StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
        if (!track(escapeAccepted)) return;
        string closeDetail = escapeAccepted && flyoutClosed && after.Visible
            ? "Flyout systray tertutup dengan Esc dan panel tetap terlihat."
            : $"Flyout tertutup: {flyoutClosed}; panel terlihat: {after.Visible}; " +
              $"{(string.IsNullOrEmpty(after.Reason) ? "panel tetap tampil" : after.Reason)}";
        entries.Add(new CheckEntry(scenario, "Systray dan Esc",
            escapeAccepted && flyoutClosed && after.Visible ? CheckStatus.Pass : CheckStatus.Fail,
            closeDetail));
        if (!flyoutClosed) abort("flyout systray masih terbuka setelah Esc");
    }

    private static AutomationElement? FindSystrayOverflowButton(TaskbarHostInfo host)
    {
        try
        {
            AutomationElement root = AutomationElement.FromHandle(host.Handle);
            AutomationElementCollection buttons = root.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement element in buttons)
            {
                AutomationElement.AutomationElementInformation current = element.Current;
                if (MatchesOverflowLabel(current.Name) ||
                    MatchesOverflowLabel(current.AutomationId) ||
                    MatchesOverflowLabel(current.HelpText))
                {
                    return element;
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or
            COMException or UnauthorizedAccessException or TimeoutException or ArgumentException)
        {
            // UIA can transiently fail while Explorer rebuilds the taskbar; report NeedsReview.
        }
        return null;
    }

    private static bool MatchesOverflowLabel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return value.Contains("hidden icon", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("show hidden", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("ikon tersembunyi", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("overflow", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("chevron", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> WaitForOverflowWindowAsync(
        uint explorerProcessId,
        bool visible,
        TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (true)
        {
            bool found = FindOverflowWindow(explorerProcessId) != IntPtr.Zero;
            if (found == visible) return true;
            if (stopwatch.Elapsed >= timeout) return false;
            await Task.Delay(80);
        }
    }

    private static IntPtr FindOverflowWindow(uint explorerProcessId)
    {
        foreach (IntPtr window in AllTopLevelWindows())
        {
            NativeMethods.GetWindowThreadProcessId(window, out uint processId);
            if (processId != explorerProcessId || !NativeMethods.IsWindowDisplayed(window)) continue;
            string className = NativeMethods.GetWindowClassName(window);
            if (className.Contains("overflow", StringComparison.OrdinalIgnoreCase) ||
                className.Contains("xamlisland", StringComparison.OrdinalIgnoreCase))
                return window;
        }
        return IntPtr.Zero;
    }

    private static HashSet<IntPtr> AllTopLevelWindows()
    {
        // FindWindowEx starting from the desktop crosses shell z-bands that
        // EnumWindows alone may skip on Windows 11; merge both for safety.
        var windows = new HashSet<IntPtr>(NativeMethods.EnumerateTopLevelWindows());
        NativeMethods.EnumWindows((window, _) =>
        {
            windows.Add(window);
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    private static readonly string[] ShellProcessNames =
    [
        "explorer", "SearchHost", "SearchApp", "SearchUI", "StartMenuExperienceHost",
        "ShellExperienceHost", "TextInputHost"
    ];
    private static readonly string[] TaskbarShellClasses = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"];
    private static readonly TimeSpan ShellFlyoutTimeout = TimeSpan.FromSeconds(5);

    private sealed record ShellSnapshot(HashSet<IntPtr> Windows, HashSet<string> UiaKeys);

    private static async Task RunFlyoutCheckAsync(
        List<CheckEntry> entries,
        string scenario,
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts,
        Rect screenBounds,
        string outputDirectory,
        string checkName,
        string label,
        Func<Task<bool>> sendOpen,
        string screenshotName,
        string caption,
        Func<bool, bool> track,
        Action<string> abort)
    {
        if (PanelIntentionallyHidden(panel, expectedHosts))
        {
            entries.Add(new CheckEntry(scenario, checkName, CheckStatus.NeedsReview,
                $"Panel disembunyikan karena taskbar penuh; flyout {label} tidak diuji terhadap panel."));
            return;
        }
        ShellSnapshot before = CaptureShellSnapshot();
        if (!track(await sendOpen())) return;
        // Wait for the shell flyout itself to appear before judging the panel.
        // Search, Start, and Task View can be slow on their first cold open.
        bool opened = await WaitForShellFlyoutAsync(before, ShellFlyoutTimeout);
        if (!opened) await Task.Delay(400);
        StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
        AddScreenshot(entries, scenario, screenshotName, screenBounds, outputDirectory, caption);
        (bool escapeAccepted, bool closed) = await CloseShellFlyoutAsync(before, opened);
        if (!escapeAccepted)
        {
            track(false);
            return;
        }
        StepResult after = await WaitForPanelAsync(panel, expectedHosts, TimeSpan.FromSeconds(2));
        if (!after.Visible && !PanelIntentionallyHidden(panel, expectedHosts))
            after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
        if (!closed)
        {
            abort($"flyout {label} masih terbuka setelah Esc");
            entries.Add(new CheckEntry(scenario, checkName, CheckStatus.Fail,
                $"Flyout {label} masih terdeteksi terbuka setelah Esc; " +
                DescribeFailure(during, after, label, "Esc")));
            return;
        }
        if (PanelIntentionallyHidden(panel, expectedHosts))
        {
            entries.Add(new CheckEntry(scenario, checkName, CheckStatus.NeedsReview,
                $"Panel disembunyikan karena taskbar penuh setelah flyout {label} ditutup; " +
                DescribeFailure(during, after, label, "Esc")));
            return;
        }
        bool ok = during.Visible && after.Visible;
        if (!ok)
        {
            entries.Add(new CheckEntry(scenario, checkName, CheckStatus.Fail,
                DescribeFailure(during, after, label, "Esc") +
                (opened ? "" : $"; flyout {label} tidak terdeteksi terbuka")));
            return;
        }
        if (!opened)
        {
            entries.Add(new CheckEntry(scenario, checkName, CheckStatus.NeedsReview,
                $"Flyout {label} tidak terdeteksi terbuka lewat jendela shell maupun UI Automation; " +
                $"panel terlihat dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk. " +
                $"Jendela di titik panel: {DescribePanelCenterHit(panel, expectedHosts)}."));
            return;
        }
        entries.Add(new CheckEntry(scenario, checkName, CheckStatus.Pass,
            $"Flyout {label} terdeteksi terbuka; panel terlihat dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk."));
    }

    /// <summary>Watches panel visibility for three seconds and flags repeated show/hide transitions as flicker.</summary>
    /// <param name="scenario">Scenario label.</param>
    /// <param name="panel">Panel harness with active windows.</param>
    /// <param name="hosts">Taskbar hosts whose panel windows are watched.</param>
    /// <returns>One check entry describing whether the panel stayed stable.</returns>
    private static async Task<IReadOnlyList<CheckEntry>> WatchPanelStabilityAsync(
        string scenario, PanelHarness panel, IReadOnlyList<TaskbarHostInfo> hosts)
    {
        var trace = new List<string>();
        bool? last = null;
        int transitions = 0;
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(3))
        {
            bool visible = panel.FindPanelWindows(hosts).Any(window => NativeMethods.IsWindowDisplayed(window.Handle));
            if (last is bool previous && previous != visible)
            {
                transitions++;
                trace.Add($"{watch.ElapsedMilliseconds}ms={(visible ? "tampil" : "sembunyi")}");
            }
            last = visible;
            await Task.Delay(40);
        }
        string diagnostics = panel.RecentDiagnostics(6);
        if (transitions == 0)
        {
            return [new CheckEntry(scenario, "Panel tidak berkedip",
                last == true ? CheckStatus.Pass : CheckStatus.NeedsReview,
                last == true
                    ? "Panel tetap tampil stabil selama 3 dtk pemantauan."
                    : $"Panel tidak tampil selama 3 dtk pemantauan; diagnostik: {diagnostics}")];
        }
        if (transitions == 1 && last == false && PanelIntentionallyHidden(panel, hosts))
        {
            return [new CheckEntry(scenario, "Panel tidak berkedip", CheckStatus.NeedsReview,
                $"Panel disembunyikan karena taskbar penuh; transisi: {string.Join(", ", trace)}; " +
                $"diagnostik: {diagnostics}")];
        }
        return [new CheckEntry(scenario, "Panel tidak berkedip", CheckStatus.Fail,
            $"Panel berubah tampil/sembunyi {transitions}x dalam 3 dtk: {string.Join(", ", trace)}; " +
            $"diagnostik: {diagnostics}")];
    }

    /// <summary>True when no panel window is displayed because the app reports a full taskbar or a pending placement.</summary>
    private static bool PanelIntentionallyHidden(PanelHarness panel, IReadOnlyList<TaskbarHostInfo> hosts) =>
        !panel.FindPanelWindows(hosts).Any(window => NativeMethods.IsWindowDisplayed(window.Handle)) &&
        panel.StatusMessages.Any(status =>
            status.Contains("Taskbar penuh", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("Panel menunggu", StringComparison.OrdinalIgnoreCase));

    private static string DescribePanelCenterHit(PanelHarness panel, IReadOnlyList<TaskbarHostInfo> hosts)
    {
        PanelWindow? first = panel.FindPanelWindows(hosts)
            .FirstOrDefault(window => hosts.Any(host => host.Handle == window.Host));
        if (first is null) return "panel tidak ditemukan";
        int centerX = (int)Math.Round(first.Bounds.Left + first.Bounds.Width / 2);
        int centerY = (int)Math.Round(first.Bounds.Top + first.Bounds.Height / 2);
        return NativeMethods.DescribeWindowAt(centerX, centerY);
    }

    private static ShellSnapshot CaptureShellSnapshot() =>
        new(VisibleShellWindows(), VisibleShellUiaKeys());

    private static HashSet<IntPtr> VisibleShellWindows()
    {
        var windows = new HashSet<IntPtr>();
        var processNames = new Dictionary<uint, string>();
        foreach (IntPtr window in AllTopLevelWindows())
        {
            if (!IsShellProcess(window, processNames)) continue;
            if (!NativeMethods.IsWindowDisplayed(window)) continue;
            string className = NativeMethods.GetWindowClassName(window);
            // Taskbar internals change constantly and are not shell flyouts.
            if (TaskbarShellClasses.Contains(className, StringComparer.Ordinal)) continue;
            if (className.Length > 0) windows.Add(window);
            // Shell flyouts (Search, Task View, Start, tray overflow) are sometimes
            // child windows of a shell host rather than new top-level windows.
            NativeMethods.EnumChildWindows(window, (child, _) =>
            {
                if (NativeMethods.IsWindowDisplayed(child) &&
                    NativeMethods.GetWindowClassName(child).Length > 0)
                    windows.Add(child);
                return true;
            }, IntPtr.Zero);
        }
        return windows;
    }

    private static HashSet<string> VisibleShellUiaKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            AutomationElementCollection children = AutomationElement.RootElement.FindAll(
                TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
            var processNames = new Dictionary<uint, string>();
            foreach (AutomationElement element in children)
            {
                try
                {
                    AutomationElement.AutomationElementInformation current = element.Current;
                    if (current.ProcessId <= 0 ||
                        !IsShellProcessName((uint)current.ProcessId, processNames)) continue;
                    if (TaskbarShellClasses.Contains(current.ClassName, StringComparer.Ordinal)) continue;
                    if (current.IsOffscreen) continue;
                    Rect bounds = current.BoundingRectangle;
                    if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1) continue;
                    string key;
                    try
                    {
                        int[] runtimeId = element.GetRuntimeId();
                        key = runtimeId.Length > 0
                            ? string.Join(".", runtimeId)
                            : $"{current.ProcessId}:{current.ClassName}:{current.Name}";
                    }
                    catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException)
                    {
                        key = $"{current.ProcessId}:{current.ClassName}:{current.Name}";
                    }
                    keys.Add(key);
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException)
                {
                    // The element vanished while the shell surface was rebuilding.
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or
            COMException or UnauthorizedAccessException or TimeoutException or ArgumentException)
        {
            // UIA can transiently fail while shell surfaces rebuild; Win32 detection still runs.
        }
        return keys;
    }

    private static bool IsShellProcess(IntPtr window, Dictionary<uint, string> processNames)
    {
        NativeMethods.GetWindowThreadProcessId(window, out uint processId);
        return processId != 0 && IsShellProcessName(processId, processNames);
    }

    private static bool IsShellProcessName(uint processId, Dictionary<uint, string> processNames)
    {
        if (!processNames.TryGetValue(processId, out string? processName))
        {
            try { processName = Process.GetProcessById((int)processId).ProcessName; }
            catch (ArgumentException) { processName = ""; }
            processNames[processId] = processName;
        }
        return ShellProcessNames.Contains(processName, StringComparer.OrdinalIgnoreCase);
    }

    private static bool HasNewShellFlyout(ShellSnapshot before) =>
        VisibleShellWindows().Any(window => !before.Windows.Contains(window)) ||
        VisibleShellUiaKeys().Any(key => !before.UiaKeys.Contains(key));

    private static async Task<bool> WaitForShellFlyoutAsync(
        ShellSnapshot before,
        TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (true)
        {
            if (HasNewShellFlyout(before)) return true;
            if (stopwatch.Elapsed >= timeout) return false;
            await Task.Delay(80);
        }
    }

    private static async Task<(bool InputAccepted, bool Closed)> CloseShellFlyoutAsync(
        ShellSnapshot before,
        bool opened)
    {
        TimeSpan perAttempt = opened ? TimeSpan.FromMilliseconds(1200) : TimeSpan.FromMilliseconds(700);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!await SendEscapeAsync()) return (false, false);
            if (await WaitForShellFlyoutClosedAsync(before, perAttempt))
            {
                await Task.Delay(150);
                return (true, true);
            }
        }
        return (true, false);
    }

    private static async Task<bool> WaitForShellFlyoutClosedAsync(ShellSnapshot before, TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (true)
        {
            if (!HasNewShellFlyout(before)) return true;
            if (stopwatch.Elapsed >= timeout) return false;
            await Task.Delay(80);
        }
    }

    private static async Task<StepResult> WaitForStablePanelAsync(
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts,
        TimeSpan timeout)
    {
        StepResult step = await WaitForPanelAsync(panel, expectedHosts, timeout);
        if (!step.Visible) return step;
        await Task.Delay(250);
        (bool stillVisible, string reason) = CheckVisibleInside(panel, expectedHosts);
        return stillVisible ? step : new StepResult(false, step.ElapsedMs, $"sempat terlihat lalu {reason}");
    }

    private static async Task<StepResult> WaitForPanelAsync(
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts,
        TimeSpan timeout,
        bool allowLivePreview = false)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string reason = "";
        while (true)
        {
            (bool visible, string detail) = CheckVisibleInside(panel, expectedHosts, allowLivePreview);
            if (visible) return new StepResult(true, stopwatch.Elapsed.TotalMilliseconds, "");
            reason = detail;
            if (stopwatch.Elapsed >= timeout)
            {
                string diagnostics = panel.RecentDiagnostics(10);
                return new StepResult(false, stopwatch.Elapsed.TotalMilliseconds,
                    $"{reason}; renderer: {panel.DescribeRendererState()}; " +
                    $"panel diketahui: {panel.DescribeKnownPanels()}; " +
                    $"jendela proses: {panel.DescribeOwnWindows(expectedHosts)}; " +
                    $"{NativeMethods.DescribePeekState()}; diagnostik panel: {diagnostics}");
            }
            await Task.Delay(50);
        }
    }

    private static (bool Visible, string Reason) CheckVisibleInside(
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts,
        bool allowLivePreview = false)
    {
        IReadOnlyList<PanelWindow> windows = panel.FindPanelWindows(expectedHosts);
        foreach (TaskbarHostInfo host in expectedHosts)
        {
            PanelWindow? match = windows.FirstOrDefault(window =>
                window.Host == host.Handle && NativeMethods.IsWindowVisible(window.Handle));
            if (match is null)
            {
                PanelWindow? hidden = windows.FirstOrDefault(window => window.Host == host.Handle);
                return (false, hidden is null
                    ? $"jendela panel tidak ditemukan untuk {host.ClassName}"
                    : $"panel tersembunyi (WS_VISIBLE mati) untuk {host.ClassName}");
            }
            if (!NativeMethods.IsWindowDisplayed(match.Handle))
                return (false, $"panel {NativeMethods.DescribeDisplayState(match.Handle)} untuk {host.ClassName}");
            Rect hostBounds = NativeMethods.TryGetWindowRect(host.Handle, out Rect current) ? current : host.Bounds;
            if (!IsInside(match.Bounds, hostBounds))
                return (false, $"bounds panel {FormatRect(match.Bounds)} di luar host {FormatRect(hostBounds)}");
            // IsWindowVisible stays true when the taskbar or desktop is raised over
            // our popup (Show Desktop, shell flyouts). Probe the center pixel so the
            // report reflects what the user actually sees.
            int centerX = (int)Math.Round(match.Bounds.Left + match.Bounds.Width / 2);
            int centerY = (int)Math.Round(match.Bounds.Top + match.Bounds.Height / 2);
            if (!NativeMethods.IsWindowVisiblyAtPoint(match.Handle, centerX, centerY, allowLivePreview))
                return (false, $"panel tertutup di titik tengah ({centerX},{centerY}) oleh " +
                    NativeMethods.DescribeWindowAt(centerX, centerY));
        }
        return (true, "");
    }

    private static void AddScreenshot(
        List<CheckEntry> entries,
        string scenario,
        string name,
        Rect bounds,
        string outputDirectory,
        string caption)
    {
        int index = Screenshot.NextIndex();
        ScreenshotResult result = Screenshot.Capture(outputDirectory, $"{index:00}-{scenario}-{name}", bounds);
        if (result.RelativePath is null)
        {
            entries.Add(new CheckEntry(scenario, "Screenshot " + caption, CheckStatus.Fail,
                $"Screenshot gagal: {result.Error}"));
            return;
        }
        entries.Add(new CheckEntry(scenario, "Screenshot " + caption, CheckStatus.NeedsReview,
            $"Periksa screenshot: {caption}.", result.RelativePath));
    }

    private static bool IsInside(Rect child, Rect host) =>
        child.Left >= host.Left - 1 && child.Top >= host.Top - 1 &&
        child.Right <= host.Right + 1 && child.Bottom <= host.Bottom + 1;

    private static string FormatRect(Rect rect) =>
        $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0}) {rect.Width:0}x{rect.Height:0}";

    private static string DescribeFailure(StepResult during, StepResult after, string duringLabel, string afterLabel) =>
        $"Saat {duringLabel}: {(during.Visible ? "terlihat" : during.Reason)}; " +
        $"setelah {afterLabel}: {(after.Visible ? $"terlihat kembali dalam {FormatSeconds(after.ElapsedMs)} dtk" : after.Reason)}";

    private static string FormatInput(bool accepted, int error) =>
        accepted ? "diterima" : $"ditolak(kode {error})";

    private static string FormatSeconds(double milliseconds) =>
        (milliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);

    private readonly record struct StepResult(bool Visible, double ElapsedMs, string Reason);
}
