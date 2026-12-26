using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

/// <summary>Read-only StartAllBack and third-party taskbar measurement mode; no input, panel, or settings changes.</summary>
internal static class StartAllBackSampler
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan UnchangedRefresh = TimeSpan.FromSeconds(12);
    private const int MaxDescribePerHost = 24;
    private const string PanelTitlePrefix = "PrayerAutomation.TaskbarCountdown";
    private static readonly Dictionary<uint, string> ProcessNames = [];

    /// <summary>Samples taskbar geometry, occupancy, widget windows, and crops until the duration elapses.</summary>
    /// <param name="report">Report that receives read-only observation entries.</param>
    /// <param name="seconds">Sampling duration in seconds.</param>
    internal static async Task RunAsync(SmokeReport report, int seconds)
    {
        Console.WriteLine("Mode StartAllBack: hanya membaca keadaan taskbar dan widget. " +
            "Tidak ada tombol atau klik yang disimulasikan dan tidak ada pengaturan yang diubah. " +
            "Tampilkan taskbar pada posisi penuh, tahan beberapa detik, lalu ulangi untuk posisi atau mode lain. " +
            "Bila widget tampil, klik Detail secara manual sekali. Sampling berjalan " + seconds + " detik.");
        report.Add(new CheckEntry("startallback", "Mode pengamatan", CheckStatus.NeedsReview,
            $"Sampling read-only selama {seconds} dtk. Tidak ada input sintetis, pemasangan panel, atau perubahan " +
            "pengaturan Windows, registry, maupun config. Screenshot hanya crop area widget bila ditemukan."));
        AddEnvironmentFacts(report);

        var lastHostState = new Dictionary<IntPtr, string>();
        var lastMeasurementSignature = new Dictionary<IntPtr, string>();
        var describeCount = new Dictionary<IntPtr, int>();
        var lastDescribe = new Dictionary<IntPtr, DateTime>();
        string lastAppWindowSignature = "";
        string lastEmptyMessage = "";
        DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);

        while (DateTime.UtcNow < deadline)
        {
            IReadOnlyList<TaskbarHostInfo> hosts = HostDiscovery.FindHosts();
            if (hosts.Count == 0)
            {
                const string emptyMessage = "Tidak ada host Shell_TrayWnd atau Shell_SecondaryTrayWnd yang terdeteksi.";
                if (lastEmptyMessage != emptyMessage)
                {
                    report.Add(new CheckEntry("startallback", "Host taskbar", CheckStatus.NeedsReview, emptyMessage));
                    lastEmptyMessage = emptyMessage;
                }
            }
            else
            {
                lastEmptyMessage = "";
            }
            foreach (TaskbarHostInfo host in hosts)
            {
                if (DateTime.UtcNow >= deadline) break;
                MonitorPlacement monitorPlacement = DescribeMonitorPlacement(host);
                string owner = FileName(host.OwnerExecutable);
                string display = NativeMethods.DescribeDisplayState(host.Handle);
                string state = $"{FormatRect(host.Bounds)}|dpi={host.Dpi}|display={display}|" +
                    $"tampilPenuh={monitorPlacement.FullyOnMonitor}|owner={owner}";
                bool changed = !lastHostState.TryGetValue(host.Handle, out string? previous) || previous != state;
                if (changed)
                {
                    lastHostState[host.Handle] = state;
                    report.Add(new CheckEntry("startallback",
                        $"Keadaan {host.ClassName} 0x{host.Handle.ToInt64():X}", CheckStatus.NeedsReview,
                        $"rect={FormatRect(host.Bounds)} DPI {host.Dpi} monitor={monitorPlacement.MonitorText} " +
                        $"irisan={FormatRect(monitorPlacement.Visible)} tampilPenuh={monitorPlacement.FullyOnMonitor} " +
                        $"status={display} owner={owner}" +
                        (monitorPlacement.FullyOnMonitor
                            ? ""
                            : "; host tidak tampil penuh, slot tidak dinilai dan tidak dilaporkan aman")));
                }
                if (!monitorPlacement.FullyOnMonitor) continue;

                IReadOnlyList<IntPtr> panels = FindPanelWindows(host);
                string panelSignature = string.Join(",", panels.Select(handle =>
                    NativeMethods.TryGetWindowRect(handle, out Rect panelBounds)
                        ? $"0x{handle.ToInt64():X}:{FormatRect(panelBounds)}:{NativeMethods.DescribeDisplayState(handle)}"
                        : $"0x{handle.ToInt64():X}:rect-gagal"));
                string signature = state + "|panel=" + panelSignature;
                describeCount.TryGetValue(host.Handle, out int described);
                if (described >= MaxDescribePerHost) continue;
                lastMeasurementSignature.TryGetValue(host.Handle, out string? previousSignature);
                bool hasLast = lastDescribe.TryGetValue(host.Handle, out DateTime last);
                bool due = !hasLast || signature != previousSignature ||
                    DateTime.UtcNow - last >= UnchangedRefresh;
                if (!due) continue;
                if (hasLast && DateTime.UtcNow - last < TimeSpan.FromSeconds(1)) continue;
                lastMeasurementSignature[host.Handle] = signature;
                lastDescribe[host.Handle] = DateTime.UtcNow;
                describeCount[host.Handle] = described + 1;
                try
                {
                    await MeasureHostAsync(report, host, panels);
                }
                catch (Exception ex) when (ex is InvalidOperationException or COMException or Win32Exception or
                    UnauthorizedAccessException or ArgumentException or ExternalException)
                {
                    report.Add(new CheckEntry("startallback",
                        $"Pengukuran {host.ClassName} 0x{host.Handle.ToInt64():X}", CheckStatus.NeedsReview,
                        $"Pengukuran host gagal: {ex.GetType().Name}: {ex.Message}"));
                }
            }

            string appSignature = DescribeVisibleProductWindows(out string appText);
            if (appSignature != lastAppWindowSignature)
            {
                lastAppWindowSignature = appSignature;
                report.Add(new CheckEntry("startallback", "Jendela AyoJamaah terlihat", CheckStatus.NeedsReview,
                    appText + " (perubahan dicatat; klik Detail tetap dinilai manual)"));
            }
            if (DateTime.UtcNow >= deadline) break;
            await Task.Delay(SampleInterval);
        }
        report.Add(new CheckEntry("startallback", "Mode pengamatan selesai", CheckStatus.NeedsReview,
            "Sampling selesai. Kirim folder hasil ini beserta catatan versi StartAllBack, tema, margin/segmen, " +
            "ukuran ikon, auto-hide, dan posisi taskbar yang diuji."));
    }

    private static async Task MeasureHostAsync(SmokeReport report, TaskbarHostInfo host,
        IReadOnlyList<IntPtr> panelWindows)
    {
        IReadOnlySet<uint> productProcesses = CollectProductProcessIds(panelWindows);
        HostOccupancyProbe probe = await OccupancyDiagnostics.ProbeHostAsync(host, ProbeTimeout, productProcesses);
        string label = $"{host.ClassName} 0x{host.Handle.ToInt64():X}";
        report.Add(new CheckEntry("startallback", $"Host {label}", CheckStatus.NeedsReview, probe.Description));

        if (probe.Placement is Rect slot &&
            NativeMethods.TryGetWindowRect(host.Handle, out Rect hostWindowRect) &&
            NativeMethods.TryGetClientOriginOnScreen(host.Handle, out int clientX, out int clientY))
        {
            int offsetX = clientX - (int)Math.Round(hostWindowRect.Left);
            int offsetY = clientY - (int)Math.Round(hostWindowRect.Top);
            int left = (int)Math.Round(slot.Left) + offsetX;
            int top = (int)Math.Round(slot.Top) + offsetY;
            int right = (int)Math.Round(slot.Right) + offsetX;
            int bottom = (int)Math.Round(slot.Bottom) + offsetY;
            bool contained = NativeMethods.RegionContainsRect(
                host.Handle, left, top, right, bottom, out string regionDetail);
            report.Add(new CheckEntry("startallback", $"Region host untuk slot {label}", CheckStatus.NeedsReview,
                $"slotKlien={FormatRect(slot)} slotKoordinatJendela=({left},{top})-({right},{bottom}) " +
                $"containment={(contained ? "ya" : "tidak")}: {regionDetail}"));
        }
        else
        {
            report.Add(new CheckEntry("startallback", $"Region host untuk slot {label}", CheckStatus.NeedsReview,
                $"tidak dinilai (UIA {probe.UiaStatus} atau slot tidak tersedia); slot tidak dilaporkan aman."));
        }

        report.Add(new CheckEntry("startallback", $"Anak native {label}", CheckStatus.NeedsReview,
            DescribeNativeChildren(host, productProcesses)));

        if (panelWindows.Count == 0)
        {
            report.Add(new CheckEntry("startallback", $"Widget {label}", CheckStatus.NeedsReview,
                "Tidak ada HWND widget AyoJamaah yang terlihat terpasang pada host ini. " +
                "Bila widget seharusnya tampil, catat ini sebagai kegagalan; jangan dianggap aman."));
            return;
        }
        foreach (IntPtr widget in panelWindows)
        {
            string description = DescribeWidget(
                host, widget, report.OutputDirectory, out string? screenshot, out _);
            report.Add(new CheckEntry("startallback", $"Widget {label} 0x{widget.ToInt64():X}",
                CheckStatus.NeedsReview, description, screenshot));
        }
    }

    private static string DescribeWidget(TaskbarHostInfo host, IntPtr widget, string outputDirectory,
        out string? screenshotPath, out Rect? screenRect)
    {
        screenshotPath = null;
        screenRect = null;
        if (!NativeMethods.TryGetWindowRect(widget, out Rect rect))
            return "rect widget tidak terbaca";
        screenRect = rect;
        NativeMethods.GetWindowThreadProcessId(widget, out uint processId);
        string processName = ProcessName(processId);
        string title = NativeMethods.GetWindowTitle(widget);
        string className = NativeMethods.GetWindowClassName(widget);
        bool hasClientOrigin = NativeMethods.TryGetClientOriginOnScreen(widget, out int originX, out int originY);
        bool hasClient = NativeMethods.GetClientRect(widget, out NativeMethods.NativeRect clientRect);
        int clientWidth = hasClient ? Math.Max(0, clientRect.Right - clientRect.Left) : 0;
        int clientHeight = hasClient ? Math.Max(0, clientRect.Bottom - clientRect.Top) : 0;
        bool hasHostClient = NativeMethods.GetClientRect(host.Handle, out NativeMethods.NativeRect hostClientRect);
        int hostClientWidth = hasHostClient ? Math.Max(0, hostClientRect.Right - hostClientRect.Left) : 0;
        int hostClientHeight = hasHostClient ? Math.Max(0, hostClientRect.Bottom - hostClientRect.Top) : 0;
        bool mapped = NativeMethods.TryMapScreenRectToClient(host.Handle, rect, out Rect inHostClient);
        bool insideHostClient = mapped && hasHostClient &&
            inHostClient.Left >= -0.5 && inHostClient.Top >= -0.5 &&
            inHostClient.Right <= hostClientWidth + 0.5 && inHostClient.Bottom <= hostClientHeight + 0.5;

        NativeMethods.NativeRegionInfo widgetRegion = NativeMethods.ReadWindowRegion(widget);
        int widgetDpi = (int)NativeMethods.GetDpiForWindow(widget);
        double widgetScale = widgetDpi > 0 ? widgetDpi / 96.0 : 1.0;
        string hostRegionContainment = "tidak diuji";
        bool? hostContains = null;
        if (mapped &&
            NativeMethods.TryGetWindowRect(host.Handle, out Rect hostWindowRect) &&
            NativeMethods.TryGetClientOriginOnScreen(host.Handle, out int hostClientX, out int hostClientY))
        {
            int offsetX = hostClientX - (int)Math.Round(hostWindowRect.Left);
            int offsetY = hostClientY - (int)Math.Round(hostWindowRect.Top);
            int left = (int)Math.Round(inHostClient.Left) + offsetX;
            int top = (int)Math.Round(inHostClient.Top) + offsetY;
            int right = (int)Math.Round(inHostClient.Right) + offsetX;
            int bottom = (int)Math.Round(inHostClient.Bottom) + offsetY;
            hostContains = NativeMethods.RegionContainsRect(host.Handle, left, top, right, bottom, out hostRegionContainment);
        }

        int hits = 0;
        int totalPoints = 0;
        string miss = "";
        if (rect.Width >= 2 && rect.Height >= 2)
        {
            int minX = (int)Math.Ceiling(rect.Left);
            int minY = (int)Math.Ceiling(rect.Top);
            int maxX = (int)Math.Floor(rect.Right) - 1;
            int maxY = (int)Math.Floor(rect.Bottom) - 1;
            int inset = Math.Max(1, Math.Min((int)rect.Width, (int)rect.Height) / 4);
            (int X, int Y)[] points =
            [
                ((minX + maxX) / 2, (minY + maxY) / 2),
                (minX + inset, minY + inset),
                (maxX - inset, minY + inset),
                (minX + inset, maxY - inset),
                (maxX - inset, maxY - inset)
            ];
            foreach ((int x, int y) in points)
            {
                totalPoints++;
                if (NativeMethods.IsWindowAtPoint(widget, x, y))
                {
                    hits++;
                }
                else if (miss.Length == 0)
                {
                    miss = $"({x},{y})->{NativeMethods.DescribeWindowAt(x, y)}";
                }
            }
        }

        uint exStyle = NativeMethods.GetWindowExStyle(widget);
        string layered = "tidak layered";
        if ((exStyle & 0x00080000) != 0)
        {
            layered = NativeMethods.GetLayeredWindowAttributes(widget, out uint colorKey, out byte alpha, out uint flags)
                ? $"alpha={alpha} flags=0x{flags:X} key=0x{colorKey:X6}"
                : $"layered=tidak terbaca ({System.Runtime.InteropServices.Marshal.GetLastWin32Error()})";
        }

        string cropText;
        if (rect.Width > 0 && rect.Height > 0)
        {
            int index = Screenshot.NextIndex();
            ScreenshotResult crop = Screenshot.Capture(
                outputDirectory, $"{index:00}-startallback-widget-0x{widget.ToInt64():X}", rect);
            if (crop.RelativePath is not null)
            {
                screenshotPath = crop.RelativePath;
                cropText = $"cropPiksel={crop.PixelWidth}x{crop.PixelHeight} file={crop.RelativePath}";
            }
            else
            {
                cropText = $"crop gagal: {crop.Error}";
            }
        }
        else
        {
            cropText = "crop tidak tersedia (rect kosong)";
        }

        string containmentText = hostContains is bool value
            ? $"{(value ? "ya" : "tidak")} ({hostRegionContainment})"
            : "tidak diuji";
        return $"hwnd=0x{widget.ToInt64():X} kelas='{className}' judul='{title}' " +
            $"proses={processName}({processId}) owner=0x{NativeMethods.GetOwner(widget).ToInt64():X} " +
            $"parent=0x{NativeMethods.GetParent(widget).ToInt64():X} root=0x{NativeMethods.GetAncestor(widget, 2).ToInt64():X} " +
            $"tampil={NativeMethods.DescribeDisplayState(widget)} " +
            $"style=0x{NativeMethods.GetWindowStyle(widget):X8} exstyle=0x{exStyle:X8} layered={layered} " +
            $"dpi={widgetDpi} rect={FormatRect(rect)} " +
            $"client={clientWidth}x{clientHeight} " +
            $"clientOrigin={(hasClientOrigin ? $"({originX},{originY})" : "tidak terbaca")} " +
            $"rectDiKlienHost={(mapped ? FormatRect(inHostClient) : "gagal")} " +
            $"diDalamKlienHost={(insideHostClient ? "ya" : "tidak")} " +
            $"ukuranHwnd={rect.Width:0}x{rect.Height:0}px " +
            $"ukuranHwndDip={rect.Width / widgetScale:0.#}x{rect.Height / widgetScale:0.#}dip {cropText} " +
            $"regionWidget={DescribeRegionShort(widgetRegion)} " +
            $"regionHostMemuatWidget={containmentText} ujiTitik={hits}/{totalPoints}" +
            (miss.Length > 0 ? $"; titikGagal={miss}" : "");
    }

    private static string DescribeNativeChildren(TaskbarHostInfo host, IReadOnlySet<uint> excludedProcessIds)
    {
        var items = new List<string>();
        int count = 0;
        NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
        {
            count++;
            if (items.Count >= 24) return true;
            if (!NativeMethods.TryGetWindowRect(window, out Rect bounds)) return true;
            NativeMethods.GetWindowThreadProcessId(window, out uint processId);
            bool mapped = NativeMethods.TryMapScreenRectToClient(host.Handle, bounds, out Rect client);
            string ownerMark = processId == (uint)Environment.ProcessId
                ? " (harness)"
                : excludedProcessIds.Contains(processId) ? " (widget)" : "";
            items.Add($"[{(mapped ? FormatRect(client) : "map-gagal")}] " +
                $"kelas='{NativeMethods.GetWindowClassName(window)}' pid={processId}({ProcessName(processId)}){ownerMark} " +
                $"tampil={NativeMethods.DescribeDisplayState(window)} " +
                $"style=0x{NativeMethods.GetWindowStyle(window):X8} ex=0x{NativeMethods.GetWindowExStyle(window):X8} " +
                $"region={DescribeRegionShort(NativeMethods.ReadWindowRegion(window))}");
            return true;
        }, IntPtr.Zero);
        if (items.Count == 0) return "tidak ada anak native yang terlihat";
        string suffix = count > items.Count ? $" (dibatasi {items.Count} dari {count} anak)" : "";
        return string.Join(" | ", items) + suffix;
    }

    private static string DescribeVisibleProductWindows(out string text)
    {
        var items = new List<string>();
        var signature = new List<string>();
        foreach (IntPtr window in NativeMethods.EnumerateTopLevelWindows())
        {
            if (!NativeMethods.IsWindowVisible(window)) continue;
            NativeMethods.GetWindowThreadProcessId(window, out uint processId);
            if (processId == (uint)Environment.ProcessId) continue;
            string processName = ProcessName(processId);
            if (!processName.StartsWith("AyoJamaah", StringComparison.OrdinalIgnoreCase)) continue;
            string title = NativeMethods.GetWindowTitle(window);
            if (title.StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) continue;
            if (!NativeMethods.TryGetWindowRect(window, out Rect rect)) continue;
            string className = NativeMethods.GetWindowClassName(window);
            items.Add($"0x{window.ToInt64():X} kelas='{className}' judul='{title}' rect={FormatRect(rect)}");
            signature.Add($"{window.ToInt64():X}|{className}|{title}|{rect.Left:0},{rect.Top:0},{rect.Width:0},{rect.Height:0}");
        }
        text = items.Count == 0
            ? "tidak ada jendela utama/detail AyoJamaah yang terlihat"
            : string.Join(" | ", items);
        return string.Join(";", signature);
    }

    private static IReadOnlyList<IntPtr> FindPanelWindows(TaskbarHostInfo host)
    {
        var found = new List<IntPtr>();
        var seen = new HashSet<IntPtr>();
        void Consider(IntPtr window)
        {
            if (!seen.Add(window)) return;
            if (!NativeMethods.IsWindow(window)) return;
            string title = NativeMethods.GetWindowTitle(window);
            if (!title.StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) return;
            if (!NativeMethods.TryGetWindowRect(window, out Rect bounds) || bounds.Width <= 0 || bounds.Height <= 0)
                return;
            IntPtr parent = NativeMethods.GetParent(window);
            IntPtr owner = NativeMethods.GetOwner(window);
            IntPtr root = NativeMethods.GetAncestor(window, 2);
            bool inSubtree = parent == host.Handle || NativeMethods.IsChild(host.Handle, window);
            bool topLevelMatch = owner == host.Handle || root == host.Handle;
            double centerX = bounds.Left + bounds.Width / 2;
            double centerY = bounds.Top + bounds.Height / 2;
            bool centerInside = host.Bounds.Contains(new Point(centerX, centerY));
            if (inSubtree || topLevelMatch || centerInside) found.Add(window);
        }
        NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
        {
            Consider(window);
            return true;
        }, IntPtr.Zero);
        foreach (IntPtr window in NativeMethods.EnumerateTopLevelWindows()) Consider(window);
        found.Sort((first, second) => first.ToInt64().CompareTo(second.ToInt64()));
        return found;
    }

    private static IReadOnlySet<uint> CollectProductProcessIds(IReadOnlyList<IntPtr> panelWindows)
    {
        var ids = new HashSet<uint>();
        foreach (IntPtr widget in panelWindows)
        {
            NativeMethods.GetWindowThreadProcessId(widget, out uint processId);
            if (processId != 0) ids.Add(processId);
        }
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (InvalidOperationException)
        {
            return ids;
        }
        try
        {
            foreach (Process process in processes)
            {
                try
                {
                    string name = process.ProcessName;
                    if (name.StartsWith("AyoJamaah", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("TaskbarVisualSmoke", StringComparison.OrdinalIgnoreCase))
                        ids.Add((uint)process.Id);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                }
            }
        }
        finally
        {
            foreach (Process process in processes) process.Dispose();
        }
        return ids;
    }

    private static void AddEnvironmentFacts(SmokeReport report)
    {
        report.AddEnvironment("StartAllBack: " + FindStartAllBackVersion());
        report.AddEnvironment("Aplikasi AyoJamaah: " + DescribeProductVersion());
        AddConfigFacts(report);
        report.AddEnvironment("Catatan manual: versi StartAllBack, tema, margin/segmen, ukuran ikon, auto-hide, " +
            "dan posisi taskbar diisi dari pengaturan yang diuji.");
    }

    private static string FindStartAllBackVersion()
    {
        var running = new List<string>();
        try
        {
            foreach (Process process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        string name = process.ProcessName;
                        if (!name.Contains("StartAllBack", StringComparison.OrdinalIgnoreCase)) continue;
                        string version = "versi tidak terbaca";
                        try
                        {
                            string? raw = process.MainModule?.FileVersionInfo.FileVersion;
                            if (!string.IsNullOrWhiteSpace(raw)) version = raw;
                        }
                        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                        {
                        }
                        running.Add($"{name} pid={process.Id} versi={version}");
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                    {
                    }
                }
            }
        }
        catch (InvalidOperationException)
        {
        }
        string registry = ReadStartAllBackRegistryVersion();
        if (running.Count > 0 && registry.Length > 0) return string.Join(", ", running) + "; registry: " + registry;
        if (running.Count > 0) return string.Join(", ", running);
        if (registry.Length > 0) return registry;
        return "tidak terdeteksi (proses dan entri uninstall tidak ditemukan)";
    }

    private static string ReadStartAllBackRegistryVersion()
    {
        (RegistryKey Root, string Path)[] locations =
        [
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall")
        ];
        foreach ((RegistryKey root, string path) in locations)
        {
            try
            {
                using RegistryKey? baseKey = root.OpenSubKey(path, writable: false);
                if (baseKey is null) continue;
                foreach (string name in baseKey.GetSubKeyNames())
                {
                    try
                    {
                        using RegistryKey? entry = baseKey.OpenSubKey(name, writable: false);
                        string displayName = entry?.GetValue("DisplayName") as string ?? "";
                        if (!displayName.Contains("StartAllBack", StringComparison.OrdinalIgnoreCase)) continue;
                        string version = entry?.GetValue("DisplayVersion") as string ?? "tidak terbaca";
                        return $"{displayName} {version}";
                    }
                    catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or
                        IOException or ObjectDisposedException)
                    {
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or
                IOException or ObjectDisposedException)
            {
            }
        }
        return "";
    }

    private static string DescribeProductVersion()
    {
        try
        {
            foreach (Process process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        string name = process.ProcessName;
                        if (!name.StartsWith("AyoJamaah", StringComparison.OrdinalIgnoreCase)) continue;
                        string version = "versi tidak terbaca";
                        string location = "lokasi tidak terbaca";
                        string hash = "hash tidak terbaca";
                        try
                        {
                            ProcessModule? module = process.MainModule;
                            string? raw = module?.FileVersionInfo.FileVersion;
                            if (!string.IsNullOrWhiteSpace(raw)) version = raw;
                            string? exe = module?.FileName;
                            if (!string.IsNullOrWhiteSpace(exe))
                            {
                                location = exe;
                                string? directory = Path.GetDirectoryName(exe);
                                string dll = Path.Combine(directory ?? "", "AyoJamaah.dll");
                                if (File.Exists(dll))
                                {
                                    using FileStream stream = new(dll, FileMode.Open, FileAccess.Read,
                                        FileShare.ReadWrite | FileShare.Delete);
                                    hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                                }
                            }
                        }
                        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or
                            NotSupportedException or IOException or UnauthorizedAccessException)
                        {
                        }
                        bool sameFolder = false;
                        if (!location.StartsWith("lokasi", StringComparison.Ordinal) &&
                            Path.GetDirectoryName(location) is { Length: > 0 } folder)
                            sameFolder = string.Equals(Path.TrimEndingDirectorySeparator(folder),
                                Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);
                        return $"proses {name} pid={process.Id} versi={version} path={location} " +
                            $"dllSha256={hash} folderSamaDenganHarness={(sameFolder ? "ya" : "tidak")}";
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                    {
                    }
                }
            }
        }
        catch (InvalidOperationException)
        {
        }
        return "proses tidak ditemukan";
    }

    private static void AddConfigFacts(SmokeReport report)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PrayerAutomation", "config.json");
        if (!File.Exists(path))
        {
            report.AddEnvironment("Config widget: berkas tidak ditemukan; nilai bawaan aplikasi dipakai.");
            return;
        }
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using JsonDocument document = JsonDocument.Parse(stream);
            foreach (string key in new[] { "taskbar_widget", "taskbar_widget_host_mode", "taskbar_widget_monitor_mode" })
            {
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty(key, out JsonElement value))
                    report.AddEnvironment($"Config widget {key}={value}");
                else
                    report.AddEnvironment($"Config widget {key}=(tidak tersimpan; bawaan)");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            System.Security.SecurityException)
        {
            report.AddEnvironment($"Config widget: gagal dibaca ({ex.GetType().Name})");
        }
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
            bestVisible.Width >= host.Bounds.Width - 1 && bestVisible.Height >= host.Bounds.Height - 1;
        return new MonitorPlacement(fullyOnMonitor, bestMonitor, bestVisible);
    }

    private static string DescribeRegionShort(NativeMethods.NativeRegionInfo region)
    {
        string label = region.Type switch
        {
            0 => "tanpa-region",
            1 => "kosong",
            2 => "sederhana",
            3 => "kompleks",
            _ => $"jenis-{region.Type}"
        };
        if (!region.HasBox || region.Type == 1) return $"{label} box=-";
        return $"{label} box=({region.Box.Left},{region.Box.Top})-({region.Box.Right},{region.Box.Bottom})";
    }

    private static string ProcessName(uint processId)
    {
        if (processId == 0) return "?";
        lock (ProcessNames)
        {
            if (ProcessNames.TryGetValue(processId, out string? cached)) return cached;
        }
        string name = "?";
        try
        {
            using Process process = Process.GetProcessById((int)processId);
            name = process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }
        lock (ProcessNames) ProcessNames[processId] = name;
        return name;
    }

    private static string FormatRect(Rect rect) => rect.IsEmpty
        ? "(kosong)"
        : $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0}) {rect.Width:0}x{rect.Height:0}";

    private static string FileName(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "?";
        int separator = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
        return separator >= 0 ? path[(separator + 1)..] : path;
    }

    private readonly record struct MonitorPlacement(bool FullyOnMonitor, string MonitorText, Rect Visible);
}
