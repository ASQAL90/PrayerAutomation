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

        bool cursorSaved = NativeMethods.GetCursorPosition(out int savedX, out int savedY);
        bool desktopShownByHarness = false;
        bool inputDenied = false;
        bool denialRecorded = false;
        bool Track(bool accepted)
        {
            if (accepted) return true;
            inputDenied = true;
            if (!denialRecorded)
            {
                entries.Add(new CheckEntry(scenario, "Input simulasi", CheckStatus.Fail, InputDeniedMessage));
                denialRecorded = true;
            }
            return false;
        }

        Rect screenBounds = NativeMethods.GetVirtualScreenBounds();
        try
        {
            if (!inputDenied && Track(await SendShortcutAsync(VkLWin, VkD)))
            {
                desktopShownByHarness = true;
                await Task.Delay(600);
                AddScreenshot(entries, scenario, "win-d-buka", screenBounds, outputDirectory,
                    "Win+D membuka desktop; panel harus tetap terlihat bersama taskbar");
                StepResult step = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                entries.Add(new CheckEntry(scenario, "Win+D buka", step.Visible ? CheckStatus.Pass : CheckStatus.Fail,
                    step.Visible
                        ? $"Panel tetap terlihat dan berada di dalam host dalam {FormatSeconds(step.ElapsedMs)} dtk."
                        : $"Panel tidak kembali dalam {FormatSeconds(step.ElapsedMs)} dtk: {step.Reason}"));
            }

            if (!inputDenied && Track(await SendShortcutAsync(VkLWin, VkD)))
            {
                desktopShownByHarness = false;
                StepResult step = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "win-d-tutup", screenBounds, outputDirectory,
                    "Win+D menutup desktop; panel kembali ke posisi semula");
                entries.Add(new CheckEntry(scenario, "Win+D tutup", step.Visible ? CheckStatus.Pass : CheckStatus.Fail,
                    step.Visible
                        ? $"Panel kembali terlihat dalam {FormatSeconds(step.ElapsedMs)} dtk."
                        : $"Panel tidak kembali dalam {FormatSeconds(step.ElapsedMs)} dtk: {step.Reason}"));
            }

            if (!inputDenied && Track(await SendShortcutAsync(VkLWin, VkS)))
            {
                await Task.Delay(800);
                StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "search", screenBounds, outputDirectory,
                    "Win+S membuka Search; panel taskbar tidak terpotong");
                if (!Track(await SendEscapeAsync())) inputDenied = true;
                StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                bool ok = during.Visible && after.Visible;
                entries.Add(new CheckEntry(scenario, "Win+S dan Esc", ok ? CheckStatus.Pass : CheckStatus.Fail,
                    ok
                        ? $"Panel terlihat saat Search dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk."
                        : DescribeFailure(during, after, "Search", "Esc")));
            }

            if (!inputDenied && Track(await SendShortcutAsync(VkLWin, VkTab)))
            {
                await Task.Delay(800);
                StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "task-view", screenBounds, outputDirectory,
                    "Win+Tab membuka Task View; panel taskbar tidak terpotong");
                if (!Track(await SendEscapeAsync())) inputDenied = true;
                StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                bool ok = during.Visible && after.Visible;
                entries.Add(new CheckEntry(scenario, "Win+Tab dan Esc", ok ? CheckStatus.Pass : CheckStatus.Fail,
                    ok
                        ? $"Panel terlihat saat Task View dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk."
                        : DescribeFailure(during, after, "Task View", "Esc")));
            }

            if (!inputDenied && Track(await SendKeyPressAsync(VkLWin)))
            {
                await Task.Delay(600);
                StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "start", screenBounds, outputDirectory,
                    "Tombol Start terbuka; panel taskbar tidak terpotong");
                if (!Track(await SendEscapeAsync())) inputDenied = true;
                StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                bool ok = during.Visible && after.Visible;
                entries.Add(new CheckEntry(scenario, "Tombol Start dan Esc", ok ? CheckStatus.Pass : CheckStatus.Fail,
                    ok
                        ? $"Panel terlihat saat Start dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk."
                        : DescribeFailure(during, after, "Start", "Esc")));
            }

            if (!inputDenied)
            {
                await SystrayCheckAsync(
                    entries, scenario, panel, expectedHosts, screenBounds, outputDirectory, Track);
            }

            if (!inputDenied)
            {
                bool winDown = NativeMethods.SendKey(VkLWin, keyDown: true);
                await Task.Delay(60);
                bool commaDown = NativeMethods.SendKey(VkOemComma, keyDown: true);
                if (Track(winDown && commaDown))
                {
                    await Task.Delay(600);
                    StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                    AddScreenshot(entries, scenario, "peek", screenBounds, outputDirectory,
                        "Peek (Win+,) ditahan; panel taskbar tetap rapi");
                    bool commaReleased = NativeMethods.SendKey(VkOemComma, keyDown: false);
                    await Task.Delay(150);
                    bool winReleased = NativeMethods.SendKey(VkLWin, keyDown: false);
                    bool modifiersReleased = await ReleaseModifiersAsync();
                    if (!Track(commaReleased && winReleased && modifiersReleased)) inputDenied = true;
                    await Task.Delay(600);
                    StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                    bool ok = during.Visible && after.Visible;
                    entries.Add(new CheckEntry(scenario, "Peek (Win+,)", ok ? CheckStatus.Pass : CheckStatus.Fail,
                        ok
                            ? $"Panel terlihat selama Peek dan tetap terlihat setelah dilepas."
                            : DescribeFailure(during, after, "Peek", "dilepas")));
                }
            }

            if (!inputDenied)
            {
                bool clickInputAccepted = await ClickCheckAsync(
                    entries, scenario, panel, expectedHosts, outputDirectory);
                if (clickInputAccepted)
                {
                    entries.Add(new CheckEntry(scenario, "Input simulasi", CheckStatus.Pass,
                        "Semua input simulasi diterima."));
                }
            }
        }
        finally
        {
            await ReleaseInputAsync();
            if (desktopShownByHarness)
            {
                await SendShortcutAsync(VkLWin, VkD);
                await Task.Delay(300);
                await ReleaseInputAsync();
            }
            if (cursorSaved) NativeMethods.SetCursorPosition(savedX, savedY);
        }
        return entries;
    }

    /// <summary>Releases every synthetic key immediately; safe from ProcessExit handlers.</summary>
    internal static void ReleaseHeldKeysNow()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            NativeMethods.SendKey(VkOemComma, keyDown: false);
            foreach (ushort vk in ModifierKeys) NativeMethods.SendKey(vk, keyDown: false);
            if (!ModifierKeys.Any(NativeMethods.IsKeyDown)) return;
            Thread.Sleep(60);
        }
    }

    private static async Task<bool> ReleaseModifiersAsync()
    {
        // A shell flyout can swallow the key-up for Win. Send explicit releases
        // with gaps, then verify through GetAsyncKeyState and retry until clear.
        for (int attempt = 0; attempt < 6; attempt++)
        {
            foreach (ushort vk in ModifierKeys) NativeMethods.SendKey(vk, keyDown: false);
            await Task.Delay(120);
            if (!ModifierKeys.Any(NativeMethods.IsKeyDown)) return true;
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
        bool clicked = false;
        bool visible = false;
        bool focusOk = false;
        int clickError = 0;
        try
        {
            clicked = NativeMethods.SendLeftClickAt(centerX, centerY);
            if (!clicked) clickError = NativeMethods.GetLastInputError();
            await Task.Delay(400);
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

        if (!clicked)
        {
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Fail,
                $"Klik panel ditolak: SendInput mouse gagal di ({centerX},{centerY}) " +
                $"(kode {clickError}); pastikan jendela uji aktif dan desktop tidak terkunci."));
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
        Func<bool, bool> track)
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
        bool clicked = false;
        int clickError = 0;
        bool flyoutOpened = false;
        StepResult during = default;
        try
        {
            clicked = NativeMethods.SendLeftClickAt(clickX, clickY);
            if (!clicked)
            {
                clickError = NativeMethods.GetLastInputError();
            }
            else
            {
                flyoutOpened = await WaitForOverflowWindowAsync(host.ProcessId, true, TimeSpan.FromSeconds(2));
                await Task.Delay(250);
                if (flyoutOpened) flyoutOpened = await WaitForOverflowWindowAsync(host.ProcessId, true, TimeSpan.FromMilliseconds(100));
                if (flyoutOpened) during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
            }
        }
        finally
        {
            if (saved) NativeMethods.SetCursorPosition(savedX, savedY);
        }

        if (!track(clicked)) return;
        if (!flyoutOpened)
        {
            AddScreenshot(entries, scenario, "systray-tidak-terbuka", screenBounds, outputDirectory,
                "Klik tombol ikon tersembunyi; flyout systray tidak terdeteksi");
            entries.Add(new CheckEntry(scenario, "Systray terbuka", CheckStatus.Fail,
                "Tombol ikon tersembunyi diklik, tetapi flyout systray tidak terdeteksi dalam 2 dtk."));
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
        IntPtr found = IntPtr.Zero;
        NativeMethods.EnumWindows((window, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(window, out uint processId);
            if (processId != explorerProcessId || !NativeMethods.IsWindowDisplayed(window)) return true;
            string className = NativeMethods.GetWindowClassName(window);
            if (className.Contains("overflow", StringComparison.OrdinalIgnoreCase) ||
                className.Contains("xamlisland", StringComparison.OrdinalIgnoreCase))
            {
                found = window;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static async Task<StepResult> WaitForPanelAsync(
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts,
        TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string reason = "";
        while (true)
        {
            (bool visible, string detail) = CheckVisibleInside(panel, expectedHosts);
            if (visible) return new StepResult(true, stopwatch.Elapsed.TotalMilliseconds, "");
            reason = detail;
            if (stopwatch.Elapsed >= timeout) return new StepResult(false, stopwatch.Elapsed.TotalMilliseconds, reason);
            await Task.Delay(50);
        }
    }

    private static (bool Visible, string Reason) CheckVisibleInside(
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> expectedHosts)
    {
        IReadOnlyList<PanelWindow> windows = panel.FindPanelWindows(expectedHosts);
        foreach (TaskbarHostInfo host in expectedHosts)
        {
            PanelWindow? match = windows.FirstOrDefault(window =>
                window.Host == host.Handle && NativeMethods.IsWindowVisible(window.Handle));
            if (match is null) return (false, $"panel tidak terlihat untuk {host.ClassName}");
            if (!NativeMethods.IsWindowDisplayed(match.Handle))
                return (false, $"panel {NativeMethods.DescribeDisplayState(match.Handle)} untuk {host.ClassName}");
            Rect hostBounds = NativeMethods.TryGetWindowRect(host.Handle, out Rect current) ? current : host.Bounds;
            if (!IsInside(match.Bounds, hostBounds))
                return (false, $"bounds panel {FormatRect(match.Bounds)} di luar host {FormatRect(hostBounds)}");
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

    private static string FormatSeconds(double milliseconds) =>
        (milliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);

    private readonly record struct StepResult(bool Visible, double ElapsedMs, string Reason);
}
