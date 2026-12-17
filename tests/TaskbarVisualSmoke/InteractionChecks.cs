using System.Diagnostics;
using System.Globalization;
using System.Windows;

/// <summary>Simulates taskbar-sensitive shortcuts, a panel click, and cleanup.</summary>
internal static class InteractionChecks
{
    private const ushort VkEscape = 0x1B;
    private const ushort VkTab = 0x09;
    private const ushort VkD = 0x44;
    private const ushort VkS = 0x53;
    private const ushort VkLWin = 0x5B;
    private const ushort VkOemComma = 0xBC;
    private static readonly TimeSpan RecoveryTimeout = TimeSpan.FromSeconds(2);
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
            .Where(window => NativeMethods.IsWindowVisible(window.Handle))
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
            if (!inputDenied && Track(NativeMethods.SendShortcut(VkLWin, VkD)))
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

            if (!inputDenied && Track(NativeMethods.SendShortcut(VkLWin, VkD)))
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

            if (!inputDenied && Track(NativeMethods.SendShortcut(VkLWin, VkS)))
            {
                await Task.Delay(800);
                StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "search", screenBounds, outputDirectory,
                    "Win+S membuka Search; panel taskbar tidak terpotong");
                Track(NativeMethods.SendKey(VkEscape, keyDown: true) & NativeMethods.SendKey(VkEscape, keyDown: false));
                StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                bool ok = during.Visible && after.Visible;
                entries.Add(new CheckEntry(scenario, "Win+S dan Esc", ok ? CheckStatus.Pass : CheckStatus.Fail,
                    ok
                        ? $"Panel terlihat saat Search dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk."
                        : $"Saat Search: {during.Reason}; setelah Esc: {after.Reason}"));
            }

            if (!inputDenied && Track(NativeMethods.SendShortcut(VkLWin, VkTab)))
            {
                await Task.Delay(800);
                StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "task-view", screenBounds, outputDirectory,
                    "Win+Tab membuka Task View; panel taskbar tidak terpotong");
                Track(NativeMethods.SendKey(VkEscape, keyDown: true) & NativeMethods.SendKey(VkEscape, keyDown: false));
                StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                bool ok = during.Visible && after.Visible;
                entries.Add(new CheckEntry(scenario, "Win+Tab dan Esc", ok ? CheckStatus.Pass : CheckStatus.Fail,
                    ok
                        ? $"Panel terlihat saat Task View dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk."
                        : $"Saat Task View: {during.Reason}; setelah Esc: {after.Reason}"));
            }

            if (!inputDenied && Track(NativeMethods.SendKey(VkLWin, keyDown: true) &
                NativeMethods.SendKey(VkLWin, keyDown: false)))
            {
                await Task.Delay(600);
                StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "start", screenBounds, outputDirectory,
                    "Tombol Start terbuka; panel taskbar tidak terpotong");
                Track(NativeMethods.SendKey(VkEscape, keyDown: true) & NativeMethods.SendKey(VkEscape, keyDown: false));
                StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                bool ok = during.Visible && after.Visible;
                entries.Add(new CheckEntry(scenario, "Tombol Start dan Esc", ok ? CheckStatus.Pass : CheckStatus.Fail,
                    ok
                        ? $"Panel terlihat saat Start dan kembali dalam {FormatSeconds(after.ElapsedMs)} dtk."
                        : $"Saat Start: {during.Reason}; setelah Esc: {after.Reason}"));
            }

            if (!inputDenied && Track(NativeMethods.SendKey(VkLWin, keyDown: true) &
                NativeMethods.SendKey(VkOemComma, keyDown: true)))
            {
                await Task.Delay(600);
                StepResult during = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                AddScreenshot(entries, scenario, "peek", screenBounds, outputDirectory,
                    "Peek (Win+,) ditahan; panel taskbar tetap rapi");
                Track(NativeMethods.SendKey(VkOemComma, keyDown: false) &
                    NativeMethods.SendKey(VkLWin, keyDown: false));
                await Task.Delay(600);
                StepResult after = await WaitForPanelAsync(panel, expectedHosts, RecoveryTimeout);
                bool ok = during.Visible && after.Visible;
                entries.Add(new CheckEntry(scenario, "Peek (Win+,)", ok ? CheckStatus.Pass : CheckStatus.Fail,
                    ok
                        ? $"Panel terlihat selama Peek dan tetap terlihat setelah dilepas."
                        : $"Saat Peek: {during.Reason}; setelah dilepas: {after.Reason}"));
            }

            if (!inputDenied)
            {
                await ClickCheckAsync(entries, scenario, panel, expectedHosts, outputDirectory);
                entries.Add(new CheckEntry(scenario, "Input simulasi", CheckStatus.Pass,
                    "Semua input simulasi diterima."));
            }
        }
        finally
        {
            NativeMethods.SendKey(VkOemComma, keyDown: false);
            NativeMethods.SendKey(VkLWin, keyDown: false);
            NativeMethods.SendKey(VkEscape, keyDown: true);
            NativeMethods.SendKey(VkEscape, keyDown: false);
            if (desktopShownByHarness)
            {
                NativeMethods.SendShortcut(VkLWin, VkD);
                await Task.Delay(300);
            }
            if (cursorSaved) NativeMethods.SetCursorPosition(savedX, savedY);
        }
        return entries;
    }

    private static async Task ClickCheckAsync(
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
                window.Host == host.Handle && NativeMethods.IsWindowVisible(window.Handle));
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
            return;
        }

        bool saved = NativeMethods.GetCursorPosition(out int savedX, out int savedY);
        IntPtr foregroundBefore = NativeMethods.GetForegroundWindowHandle();
        int countBefore = panel.OpenDetailCount;
        int centerX = (int)Math.Round(target.Bounds.Left + target.Bounds.Width / 2);
        int centerY = (int)Math.Round(target.Bounds.Top + target.Bounds.Height / 2);
        bool clicked = false;
        bool visible = false;
        bool focusOk = false;
        try
        {
            clicked = NativeMethods.SetCursorPosition(centerX, centerY) && NativeMethods.SendLeftClick();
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
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Fail, InputDeniedMessage));
            return;
        }
        if (countOk && visible && focusOk)
        {
            entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Pass,
                "Klik panel memanggil Detail tepat satu kali, panel tetap terlihat, dan fokus tidak berpindah."));
            return;
        }
        var problems = new List<string>();
        if (!countOk) problems.Add($"callback Detail dipanggil {panel.OpenDetailCount - countBefore} kali");
        if (!visible) problems.Add("panel tidak terlihat setelah klik");
        if (!focusOk) problems.Add("fokus jendela depan berpindah");
        entries.Add(new CheckEntry(scenario, "Klik panel membuka Detail", CheckStatus.Fail,
            string.Join("; ", problems)));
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

    private static string FormatSeconds(double milliseconds) =>
        (milliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);

    private readonly record struct StepResult(bool Visible, double ElapsedMs, string Reason);
}
