using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;

/// <summary>Opt-in Explorer restart check that verifies host and panel reattachment.</summary>
internal static class ExplorerRestartCheck
{
    private static readonly TimeSpan HostStopTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RestartTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Restarts Explorer and verifies a new taskbar host receives the live panel.</summary>
    /// <param name="scenario">Scenario label.</param>
    /// <param name="panel">Live panel harness that must reattach itself.</param>
    /// <param name="oldHosts">Hosts observed before the restart.</param>
    /// <param name="outputDirectory">Report folder for screenshots.</param>
    /// <param name="confirmed">True when the user typed the confirmation.</param>
    /// <returns>Check entries for the restart sequence.</returns>
    internal static async Task<IReadOnlyList<CheckEntry>> RunAsync(
        string scenario,
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> oldHosts,
        string outputDirectory,
        bool confirmed)
    {
        var entries = new List<CheckEntry>();
        if (!confirmed)
        {
            entries.Add(new CheckEntry(scenario, "Restart Explorer", CheckStatus.Skipped,
                "Tidak dikonfirmasi pengguna."));
            return entries;
        }

        Process[] explorerProcesses = Process.GetProcessesByName("explorer");
        if (explorerProcesses.Length == 0)
        {
            entries.Add(new CheckEntry(scenario, "Restart Explorer", CheckStatus.Skipped,
                "Proses explorer.exe tidak ditemukan."));
            return entries;
        }

        var oldHandles = oldHosts.Select(host => host.Handle).ToHashSet();
        Rect screenBounds = NativeMethods.GetVirtualScreenBounds();
        AddScreenshot(entries, scenario, "explorer-sebelum", screenBounds, outputDirectory,
            "Sebelum Explorer dimulai ulang; panel terpasang di taskbar");

        bool attemptedStop = false;
        string startError = "";
        try
        {
            foreach (Process process in explorerProcesses)
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or
                    NotSupportedException)
                {
                }
            }
            attemptedStop = true;

            Stopwatch stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < HostStopTimeout &&
                oldHandles.Any(handle => NativeMethods.IsWindow(handle)))
            {
                await Task.Delay(100);
            }

            if (Process.GetProcessesByName("explorer").Length == 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or
                    FileNotFoundException)
                {
                    startError = ex.Message;
                }
            }

            stopwatch.Restart();
            IReadOnlyList<TaskbarHostInfo> newHosts = [];
            bool hostFound = false;
            bool panelAttached = false;
            while (stopwatch.Elapsed < RestartTimeout)
            {
                IReadOnlyList<TaskbarHostInfo> discovered = HostDiscovery.FindHosts();
                newHosts = discovered
                    .Where(HostDiscovery.IsExplorerHost)
                    .Where(host => !oldHandles.Contains(host.Handle))
                    .ToList();
                hostFound = newHosts.Count > 0;
                if (hostFound)
                {
                    IReadOnlyList<PanelWindow> windows = panel.FindPanelWindows(newHosts);
                    panelAttached = windows.Any(window =>
                        newHosts.Any(host => host.Handle == window.Host) &&
                        NativeMethods.IsWindowVisible(window.Handle) &&
                        IsInside(window.Bounds, HostBounds(newHosts, window.Host)));
                }
                if (hostFound && panelAttached) break;
                await Task.Delay(250);
            }
            double elapsedSeconds = stopwatch.Elapsed.TotalSeconds;

            entries.Add(new CheckEntry(scenario, "Explorer restart: host baru",
                hostFound ? CheckStatus.Pass : CheckStatus.Fail,
                hostFound
                    ? $"{newHosts.Count} host taskbar Explorer baru dengan handle berbeda dalam {FormatSeconds(elapsedSeconds)} dtk."
                    : $"{FormatSeconds(elapsedSeconds)} dtk tanpa host taskbar Explorer baru." +
                      (startError.Length > 0 ? $" Gagal memulai explorer.exe: {startError}" : "")));

            string newHostDetail = hostFound
                ? $"; host baru {newHosts[0].ClassName} {FormatRect(newHosts[0].Bounds)} DPI {newHosts[0].Dpi}"
                : "";
            entries.Add(new CheckEntry(scenario, "Explorer restart: panel terpasang ulang",
                panelAttached ? CheckStatus.Pass : CheckStatus.Fail,
                panelAttached
                    ? $"Panel terpasang dan terlihat di host baru dalam {FormatSeconds(elapsedSeconds)} dtk{newHostDetail}."
                    : (hostFound
                        ? $"{FormatSeconds(elapsedSeconds)} dtk panel belum terpasang di host baru."
                        : $"{FormatSeconds(elapsedSeconds)} dtk host baru belum tersedia; jalankan explorer.exe bila taskbar tidak muncul.") +
                      (startError.Length > 0 ? $" Gagal memulai explorer.exe: {startError}" : "")));
        }
        finally
        {
            if (attemptedStop && Process.GetProcessesByName("explorer").Length == 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or
                    FileNotFoundException)
                {
                }
            }
            foreach (Process process in explorerProcesses) process.Dispose();
        }

        AddScreenshot(entries, scenario, "explorer-sesudah", screenBounds, outputDirectory,
            "Sesudah Explorer dimulai ulang; panel harus terpasang di taskbar baru");
        return entries;
    }

    private static Rect HostBounds(IReadOnlyList<TaskbarHostInfo> hosts, IntPtr handle)
    {
        TaskbarHostInfo? host = hosts.FirstOrDefault(candidate => candidate.Handle == handle);
        if (host is null) return Rect.Empty;
        return NativeMethods.TryGetWindowRect(handle, out Rect current) ? current : host.Bounds;
    }

    private static bool IsInside(Rect child, Rect host) =>
        child.Left >= host.Left - 1 && child.Top >= host.Top - 1 &&
        child.Right <= host.Right + 1 && child.Bottom <= host.Bottom + 1;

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

    private static string FormatRect(Rect rect) =>
        $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0}) {rect.Width:0}x{rect.Height:0}";

    private static string FormatSeconds(double seconds) =>
        seconds.ToString("0.0", CultureInfo.InvariantCulture);
}
