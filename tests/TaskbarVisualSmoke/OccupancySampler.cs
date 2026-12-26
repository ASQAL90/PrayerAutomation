using System.Windows;

/// <summary>Read-only occupancy sampling mode; no input, no panel, and no settings changes.</summary>
internal static class OccupancySampler
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan DescribeThrottle = TimeSpan.FromSeconds(2);
    private const int MaxDescribePerHost = 10;

    /// <summary>Samples taskbar hosts until the requested duration elapses.</summary>
    /// <param name="report">Report that receives host state and occupancy entries.</param>
    /// <param name="seconds">Sampling duration in seconds.</param>
    internal static async Task RunAsync(SmokeReport report, int seconds)
    {
        Console.WriteLine("Mode occupancy: tidak ada tombol atau klik yang disimulasikan. " +
            "Tampilkan taskbar Layar utama, tahan sekitar 3 detik, lalu jauhkan kursor. " +
            "Ulangi untuk taskbar layar sekunder. Pada sembunyi otomatis, tampilkan satu taskbar " +
            "pada satu waktu. Sampling berjalan " + seconds + " detik.");
        report.Add(new CheckEntry("occupancy", "Mode pengamatan", CheckStatus.NeedsReview,
            $"Sampling read-only selama {seconds} dtk. Tidak ada input, panel, screenshot, atau perubahan pengaturan."));

        var lastState = new Dictionary<IntPtr, string>();
        var describeCount = new Dictionary<IntPtr, int>();
        var lastDescribe = new Dictionary<IntPtr, DateTime>();
        DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            IReadOnlyList<TaskbarHostInfo> hosts = HostDiscovery.FindHosts()
                .Where(HostDiscovery.IsExplorerHost)
                .ToList();
            if (hosts.Count == 0)
            {
                report.Add(new CheckEntry("occupancy", "Host taskbar", CheckStatus.NeedsReview,
                    "Tidak ada host Explorer yang terdeteksi pada sampel ini."));
            }
            foreach (TaskbarHostInfo host in hosts)
            {
                MonitorPlacement placement = DescribeMonitorPlacement(host);
                string state = $"{FormatRect(host.Bounds)}|dpi={host.Dpi}|onMonitor={placement.FullyOnMonitor}";
                bool changed = !lastState.TryGetValue(host.Handle, out string? previous) || previous != state;
                if (changed)
                {
                    lastState[host.Handle] = state;
                    report.Add(new CheckEntry("occupancy", $"Keadaan {host.ClassName} 0x{host.Handle.ToInt64():X}",
                        CheckStatus.NeedsReview,
                        $"rect={FormatRect(host.Bounds)} DPI {host.Dpi} monitor={placement.MonitorText} " +
                        $"irisan={FormatRect(placement.Visible)} onMonitor={placement.FullyOnMonitor}"));
                }
                if (!placement.FullyOnMonitor) continue;
                describeCount.TryGetValue(host.Handle, out int described);
                if (described >= MaxDescribePerHost) continue;
                lastDescribe.TryGetValue(host.Handle, out DateTime last);
                if (!changed && DateTime.UtcNow - last < DescribeThrottle) continue;
                describeCount[host.Handle] = described + 1;
                lastDescribe[host.Handle] = DateTime.UtcNow;
                string detail = await OccupancyDiagnostics.DescribeAsync([host], TimeSpan.FromSeconds(3));
                report.Add(new CheckEntry("occupancy", $"Occupancy {host.ClassName} 0x{host.Handle.ToInt64():X}",
                    CheckStatus.NeedsReview, detail));
            }
            await Task.Delay(SampleInterval);
        }
        report.Add(new CheckEntry("occupancy", "Mode pengamatan selesai", CheckStatus.NeedsReview,
            "Sampling selesai. Kirim folder hasil ini untuk analisis."));
    }

    private static MonitorPlacement DescribeMonitorPlacement(TaskbarHostInfo host)
    {
        Rect bestVisible = Rect.Empty;
        string bestMonitor = "(tidak ada)";
        foreach (NativeMethods.MonitorDetails monitor in NativeMethods.GetMonitors())
        {
            var bounds = new Rect(monitor.Left, monitor.Top, monitor.Right - monitor.Left, monitor.Bottom - monitor.Top);
            Rect visible = host.Bounds;
            visible.Intersect(bounds);
            if (visible.IsEmpty || visible.Width <= 0 || visible.Height <= 0) continue;
            if (bestVisible.IsEmpty || visible.Width * visible.Height > bestVisible.Width * bestVisible.Height)
            {
                bestVisible = visible;
                bestMonitor = FormatRect(bounds);
            }
        }
        bool fullyOnMonitor = !bestVisible.IsEmpty &&
            bestVisible.Width >= host.Bounds.Width - 1 &&
            bestVisible.Height >= host.Bounds.Height - 1;
        return new MonitorPlacement(fullyOnMonitor, bestMonitor, bestVisible);
    }

    private static string FormatRect(Rect rect) => rect.IsEmpty
        ? "(kosong)"
        : $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0}) {rect.Width:0}x{rect.Height:0}";

    private readonly record struct MonitorPlacement(bool FullyOnMonitor, string MonitorText, Rect Visible);
}
