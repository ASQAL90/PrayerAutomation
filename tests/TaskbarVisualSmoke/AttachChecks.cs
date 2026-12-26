using System.Windows;

/// <summary>Automated attach, geometry, status, and screenshot checks for one scenario.</summary>
internal static class AttachChecks
{
    private const uint WsChild = 0x40000000;
    private const uint WsPopup = 0x80000000;
    private const uint OverlayRequiredExtended = 0x08000000 | 0x00000080 | 0x00080000 | 0x00000008;
    private const double BoundsTolerance = 1.0;

    /// <summary>Waits for panel attachment and evaluates the scenario.</summary>
    internal static async Task<IReadOnlyList<CheckEntry>> RunAsync(
        string scenario,
        string mode,
        string monitorMode,
        PanelHarness panel,
        IReadOnlyList<TaskbarHostInfo> allHosts,
        IReadOnlyList<TaskbarHostInfo> selectedHosts,
        SmokeReport report)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        IReadOnlyList<PanelWindow> windows = [];
        while (DateTime.UtcNow < deadline)
        {
            windows = panel.FindPanelWindows(allHosts);
            if (selectedHosts.All(host => windows.Any(window =>
                window.Host == host.Handle && NativeMethods.IsWindowDisplayed(window.Handle)))) break;
            await Task.Delay(100);
        }
        windows = panel.FindPanelWindows(allHosts);
        // Let the WPF visual finish its first paint before the taskbar screenshot.
        if (windows.Any(window => NativeMethods.IsWindowDisplayed(window.Handle)))
            await Task.Delay(300);
        panel.RefreshRendererMode();
        IReadOnlyList<string> statuses = panel.StatusMessages;
        var entries = new List<CheckEntry>();

        entries.Add(EvaluateHostScope(scenario, selectedHosts, allHosts, windows));

        foreach (TaskbarHostInfo host in selectedHosts)
        {
            List<PanelWindow> hostWindows = windows.Where(window => window.Host == host.Handle).ToList();
            entries.Add(EvaluateModeOutcome(scenario, mode, host, hostWindows, statuses));

            foreach (PanelWindow window in hostWindows)
                entries.Add(EvaluateWindow(scenario, host, window));

            entries.Add(CaptureHostScreenshot(scenario, host, monitorMode, report.OutputDirectory));

            bool hostPanelDisplayed = hostWindows.Any(window => NativeMethods.IsWindowDisplayed(window.Handle));
            bool compactStatus = statuses.Any(status => status.Contains("ringkas", StringComparison.OrdinalIgnoreCase));
            if (!hostPanelDisplayed || compactStatus || HasBusyStatus(statuses))
            {
                string occupancyDetail = await OccupancyDiagnostics.DescribeAsync(
                    [host], TimeSpan.FromSeconds(3));
                entries.Add(new CheckEntry(scenario, $"Diagnostik occupancy {host.ClassName}", CheckStatus.NeedsReview,
                    occupancyDetail));
            }
        }

        if (statuses.Any(status => status.Contains(ProductStatusText.MissingHost, StringComparison.Ordinal)))
        {
            entries.Add(new CheckEntry(scenario, "Pesan status host", CheckStatus.Fail,
                $"Panel melaporkan host tidak ditemukan padahal {allHosts.Count} host taskbar ada."));
        }
        else if (statuses.Any(status => status.Contains("Panel taskbar belum dapat ditampilkan", StringComparison.Ordinal)))
        {
            string offending = statuses.Last(status =>
                status.Contains("Panel taskbar belum dapat ditampilkan", StringComparison.Ordinal));
            entries.Add(new CheckEntry(scenario, "Pesan status panel", CheckStatus.Fail, offending));
        }
        else
        {
            entries.Add(new CheckEntry(scenario, "Pesan status panel", CheckStatus.Pass,
                statuses.Count == 0 ? "Tidak ada pesan error dari panel." : $"Pesan terakhir: {statuses[^1]}"));
        }
        return entries;
    }

    private static CheckEntry EvaluateHostScope(
        string scenario,
        IReadOnlyList<TaskbarHostInfo> selectedHosts,
        IReadOnlyList<TaskbarHostInfo> allHosts,
        IReadOnlyList<PanelWindow> windows)
    {
        var selectedHandles = selectedHosts.Select(host => host.Handle).ToHashSet();
        List<PanelWindow> outside = windows
            .Where(window => window.Host != IntPtr.Zero && !selectedHandles.Contains(window.Host))
            .ToList();
        if (outside.Count > 0)
        {
            return new CheckEntry(scenario, "Cakupan layar", CheckStatus.Fail,
                $"{outside.Count} jendela panel terpasang di host di luar pilihan layar.");
        }
        string hostList = string.Join(", ", selectedHosts.Select(host =>
            $"{host.ClassName} {FormatRect(host.Bounds)} DPI {host.Dpi}"));
        return new CheckEntry(scenario, "Cakupan layar", CheckStatus.Pass,
            $"Host dipilih: {hostList}; total host terdeteksi: {allHosts.Count}.");
    }

    private static CheckEntry EvaluateModeOutcome(
        string scenario,
        string mode,
        TaskbarHostInfo host,
        IReadOnlyList<PanelWindow> windows,
        IReadOnlyList<string> statuses)
    {
        string hostLabel = $"{host.ClassName} {FormatRect(host.Bounds)} DPI {host.Dpi}";
        PanelWindow? embedded = windows.FirstOrDefault(window => window.IsEmbedded);
        PanelWindow? overlay = windows.FirstOrDefault(window => window.IsOverlay);
        bool malformed = windows.Any(window => !window.IsEmbedded && !window.IsOverlay);
        string lastStatus = statuses.Count == 0 ? "(tidak ada pesan)" : statuses[^1];

        if (mode == "embedded")
        {
            if (embedded is not null)
                return new CheckEntry(scenario, "Mode panel di dalam taskbar", CheckStatus.Pass,
                    $"{hostLabel}: jendela anak terpasang (renderer embedded).");
            if (overlay is not null)
                return new CheckEntry(scenario, "Mode panel di dalam taskbar", CheckStatus.Fail,
                    $"{hostLabel}: panel memakai hamparan padahal mode embedded diminta.");
            if (ContainsStatus(statuses, ProductStatusText.EmbeddedUnavailable))
                return new CheckEntry(scenario, "Mode panel di dalam taskbar", CheckStatus.NeedsReview,
                    "Panel di dalam taskbar tidak tersedia; pastikan sesuai matriks T09.");
            if (HasBusyStatus(statuses) || malformed)
                return new CheckEntry(scenario, "Mode panel di dalam taskbar", CheckStatus.NeedsReview,
                    $"{hostLabel}: panel belum dapat ditempatkan. Status: {lastStatus}");
            return new CheckEntry(scenario, "Mode panel di dalam taskbar", CheckStatus.Fail,
                $"{hostLabel}: jendela panel tidak ditemukan. Status: {lastStatus}");
        }
        if (mode == "overlay")
        {
            if (overlay is not null)
                return new CheckEntry(scenario, "Mode hamparan sementara", CheckStatus.Pass,
                    $"{hostLabel}: hamparan sementara terpasang.");
            if (embedded is not null)
                return new CheckEntry(scenario, "Mode hamparan sementara", CheckStatus.Fail,
                    $"{hostLabel}: panel memakai jendela anak padahal mode overlay diminta.");
            if (ContainsStatus(statuses, ProductStatusText.OverlayUnavailable))
                return new CheckEntry(scenario, "Mode hamparan sementara", CheckStatus.NeedsReview,
                    $"{hostLabel}: hamparan sementara tidak dapat diverifikasi. Status: {lastStatus}");
            if (HasBusyStatus(statuses) || malformed)
                return new CheckEntry(scenario, "Mode hamparan sementara", CheckStatus.NeedsReview,
                    $"{hostLabel}: panel belum dapat ditempatkan. Status: {lastStatus}");
            return new CheckEntry(scenario, "Mode hamparan sementara", CheckStatus.Fail,
                $"{hostLabel}: jendela panel tidak ditemukan. Status: {lastStatus}");
        }

        // Auto: embedded is preferred; overlay is valid only after the documented fallback status.
        if (embedded is not null)
            return new CheckEntry(scenario, "Mode panel otomatis", CheckStatus.Pass,
                $"{hostLabel}: panel memakai jendela anak embedded.");
        if (overlay is not null)
        {
            if (ContainsStatus(statuses, ProductStatusText.EmbeddedFallback))
                return new CheckEntry(scenario, "Mode panel otomatis", CheckStatus.Pass,
                    $"{hostLabel}: panel memakai hamparan setelah fallback yang terdokumentasi.");
            return new CheckEntry(scenario, "Mode panel otomatis", CheckStatus.Fail,
                $"{hostLabel}: panel memakai hamparan tanpa status fallback. Status: {lastStatus}");
        }
        if (HasBusyStatus(statuses) || malformed ||
            ContainsStatus(statuses, ProductStatusText.EmbeddedUnavailable) ||
            ContainsStatus(statuses, ProductStatusText.OverlayUnavailable))
        {
            return new CheckEntry(scenario, "Mode panel otomatis", CheckStatus.NeedsReview,
                $"{hostLabel}: panel belum dapat ditempatkan. Status: {lastStatus}");
        }
        return new CheckEntry(scenario, "Mode panel otomatis", CheckStatus.Fail,
            $"{hostLabel}: jendela panel tidak ditemukan. Status: {lastStatus}");
    }

    private static CheckEntry EvaluateWindow(string scenario, TaskbarHostInfo host, PanelWindow window)
    {
        var problems = new List<string>();
        string displayState = NativeMethods.DescribeDisplayState(window.Handle);
        if (displayState != "tampil") problems.Add($"jendela {displayState}");
        NativeMethods.GetWindowThreadProcessId(window.Handle, out uint processId);
        if (processId != (uint)Environment.ProcessId)
            problems.Add($"proses jendela {processId} bukan proses harness");
        if (!NativeMethods.TryGetWindowRect(window.Handle, out Rect currentBounds))
        {
            problems.Add("bounds jendela tidak terbaca");
        }
        else if (!IsInside(currentBounds, host.Bounds))
        {
            problems.Add($"bounds {FormatRect(currentBounds)} di luar host {FormatRect(host.Bounds)}");
        }
        int dpi = (int)NativeMethods.GetDpiForWindow(window.Handle);
        if (dpi != host.Dpi) problems.Add($"DPI jendela {dpi} berbeda dari host {host.Dpi}");
        uint style = NativeMethods.GetWindowStyle(window.Handle);
        uint exStyle = NativeMethods.GetWindowExStyle(window.Handle);
        if (window.IsEmbedded)
        {
            if (NativeMethods.GetParent(window.Handle) != host.Handle) problems.Add("GetParent bukan host");
            if ((style & WsChild) == 0) problems.Add("WS_CHILD tidak aktif");
            if ((style & WsPopup) != 0) problems.Add("WS_POPUP masih aktif");
            int regionType = NativeMethods.GetRegionType(window.Handle);
            if (regionType is not (2 or 3)) problems.Add($"region jendela tidak valid ({regionType})");
        }
        else if (window.IsOverlay)
        {
            // An owned popup has the host as GW_OWNER/GetParent; only WS_CHILD or a real
            // parent link (GA_PARENT) would make it a child of the taskbar.
            if ((style & WsPopup) == 0) problems.Add("WS_POPUP tidak aktif");
            if ((style & WsChild) != 0) problems.Add("WS_CHILD aktif pada overlay");
            if (NativeMethods.GetAncestor(window.Handle, 1) == host.Handle)
                problems.Add("jendela overlay menjadi child host");
            if ((exStyle & OverlayRequiredExtended) != OverlayRequiredExtended)
                problems.Add($"extended style overlay tidak lengkap (0x{exStyle:X8})");
            IntPtr owner = NativeMethods.GetOwner(window.Handle);
            if (owner != IntPtr.Zero && owner != host.Handle) problems.Add("owner overlay bukan host");
        }
        else
        {
            problems.Add("jendela panel bukan WS_CHILD maupun WS_POPUP yang dikenali");
        }

        string detail = $"{host.ClassName} {FormatRect(host.Bounds)} DPI {host.Dpi}; " +
            $"jendela 0x{window.Handle.ToInt64():X} {FormatRect(window.Bounds)} " +
            $"style 0x{style:X8} exstyle 0x{exStyle:X8} DPI {window.Dpi}";
        return problems.Count == 0
            ? new CheckEntry(scenario, "Geometri dan gaya jendela panel", CheckStatus.Pass, detail)
            : new CheckEntry(scenario, "Geometri dan gaya jendela panel", CheckStatus.Fail,
                $"{detail}; masalah: {string.Join("; ", problems)}");
    }

    private static CheckEntry CaptureHostScreenshot(
        string scenario,
        TaskbarHostInfo host,
        string monitorMode,
        string outputDirectory)
    {
        Rect bounds = NativeMethods.TryGetWindowRect(host.Handle, out Rect current) ? current : host.Bounds;
        int index = Screenshot.NextIndex();
        ScreenshotResult result = Screenshot.Capture(outputDirectory, $"{index:00}-{scenario}-{host.ClassName}", bounds);
        if (result.RelativePath is null)
        {
            return new CheckEntry(scenario, "Screenshot taskbar", CheckStatus.Fail,
                $"Screenshot {host.ClassName} gagal: {result.Error}");
        }
        return new CheckEntry(scenario, "Tampilan panel di taskbar", CheckStatus.NeedsReview,
            $"Periksa screenshot: panel tidak terpotong, tidak menutupi ikon, dan kontras wajar. " +
            $"Host {host.ClassName} ({monitorMode}).",
            result.RelativePath);
    }

    private static bool ContainsStatus(IReadOnlyList<string> statuses, string expected) =>
        !string.IsNullOrEmpty(expected) && statuses.Any(status => status.Contains(expected, StringComparison.Ordinal));

    private static bool HasBusyStatus(IReadOnlyList<string> statuses) =>
        statuses.Any(status =>
            status.Contains("Taskbar penuh", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("menunggu posisi baru", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("sedang tidak merespons", StringComparison.OrdinalIgnoreCase));

    private static bool IsInside(Rect child, Rect host) =>
        child.Left >= host.Left - BoundsTolerance &&
        child.Top >= host.Top - BoundsTolerance &&
        child.Right <= host.Right + BoundsTolerance &&
        child.Bottom <= host.Bottom + BoundsTolerance;

    private static string FormatRect(Rect rect) =>
        $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0}) {rect.Width:0}x{rect.Height:0}";
}
