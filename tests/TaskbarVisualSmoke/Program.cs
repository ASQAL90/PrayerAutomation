using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

/// <summary>Entry point for the taskbar visual smoke harness.</summary>
internal static class Program
{
    [STAThread]
    internal static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        SmokeOptions options;
        try
        {
            options = SmokeOptions.Parse(args, DateTime.Now);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        var report = new SmokeReport(options.OutputDirectory);
        bool dpiReady = NativeMethods.TryEnablePerMonitorV2();

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int exitCode = 0;
        application.Startup += async (_, _) =>
        {
            try
            {
                await RunAsync(report, options, dpiReady);
                if (!WriteReport(report))
                {
                    exitCode = 2;
                    return;
                }
                exitCode = report.ExitCode;
                Console.WriteLine($"Laporan: {report.HtmlPath}");
                TryOpenReport(report, options);
            }
            catch (Exception ex)
            {
                report.Add(new CheckEntry("Umum", "Harness berjalan", CheckStatus.Fail,
                    $"Kesalahan tak terduga: {ex.GetType().Name}: {DescribeException(ex)}"));
                exitCode = WriteReport(report) ? report.ExitCode : 2;
                Console.Error.WriteLine($"Kesalahan tak terduga: {ex.GetType().Name}: {DescribeException(ex)}");
                TryOpenReport(report, options);
            }
            finally
            {
                // Read-only observation must not send synthetic key releases or initialize input cleanup.
                if (!options.ReadOnlyMode) InteractionChecks.ReleaseHeldKeysNow();
                application.Shutdown();
            }
        };
        application.Run();
        if (!options.ReadOnlyMode) InteractionChecks.ReleaseHeldKeysNow();
        return exitCode;
    }

    private static async Task RunAsync(SmokeReport report, SmokeOptions options, bool dpiReady)
    {
        CollectEnvironment(report, dpiReady);
        report.Add(dpiReady
            ? new CheckEntry("Lingkungan", "DPI Per-Monitor V2", CheckStatus.Pass,
                "Proses berjalan dengan DPI awareness Per-Monitor V2.")
            : new CheckEntry("Lingkungan", "DPI Per-Monitor V2", CheckStatus.Fail,
                "DPI awareness Per-Monitor V2 tidak dapat diaktifkan; uji visual dihentikan."));
        if (!dpiReady) return;

        IReadOnlyList<TaskbarHostInfo> discovered = HostDiscovery.FindHosts();
        List<TaskbarHostInfo> usable = discovered.Where(HostDiscovery.IsExplorerHost).ToList();
        report.AddEnvironment($"Host taskbar: {usable.Count} usable dari {discovered.Count} kandidat");
        if (options.StartAllBack)
        {
            await StartAllBackSampler.RunAsync(report, options.StartAllBackSeconds);
            return;
        }
        if (options.Occupancy)
        {
            await OccupancySampler.RunAsync(report, options.OccupancySeconds);
            return;
        }
        if (usable.Count == 0)
        {
            report.Add(new CheckEntry("Lingkungan", "Taskbar Explorer", CheckStatus.Skipped,
                "Taskbar Explorer tidak ditemukan; uji visual memerlukan taskbar Explorer."));
            report.EnvironmentUnsupported = true;
            return;
        }

        string[] modes = options.Mode is not null ? [options.Mode] : ["auto", "embedded", "overlay"];
        List<string> monitors = options.Monitor is not null
            ? [options.Monitor]
            : usable.Count > 1 ? ["primary", "all"] : ["primary"];

        Console.WriteLine("PERINGATAN: uji ini akan mensimulasikan Win+D, Win+S, Win+Tab, tombol Start, " +
            "tombol ikon tersembunyi systray, Peek, dan klik panel. " +
            "Jangan menyentuh keyboard atau mouse. Uji dimulai dalam 3 detik. " +
            "Jika tombol Windows terasa tertahan setelah uji, tekan Ctrl+Alt+Del lalu Esc.");
        await Task.Delay(3000);

        bool restartRequested = options.IncludeExplorerRestart;
        bool restartConfirmed = false;
        if (restartRequested)
        {
            Console.Write("Restart Explorer akan menutup taskbar sementara. Ketik \"ya\" untuk melanjutkan: ");
            string? answer = Console.ReadLine();
            restartConfirmed = string.Equals(answer?.Trim(), "ya", StringComparison.OrdinalIgnoreCase);
            if (!restartConfirmed)
            {
                report.Add(new CheckEntry("Umum", "Restart Explorer", CheckStatus.Skipped,
                    "Tidak dikonfirmasi pengguna."));
            }
        }
        bool restartHandled = false;

        foreach (string mode in modes)
        {
            foreach (string monitor in monitors)
            {
                string scenario = $"{mode}-{monitor}";
                // A stuck Aero Peek layer would make every visibility check judge
                // the wrong desktop, so never start a scenario on top of it.
                if (NativeMethods.FindLivePreviewWindow() != IntPtr.Zero &&
                    !await InteractionChecks.TryRecoverPeekAsync())
                {
                    report.Add(new CheckEntry(scenario, "Desktop bersih", CheckStatus.NeedsReview,
                        $"Peek masih aktif sebelum skenario dimulai: {NativeMethods.DescribePeekState()}; " +
                        "skenario dilewati dan skenario berikutnya dilanjutkan."));
                    continue;
                }
                IReadOnlyList<TaskbarHostInfo> currentHosts = HostDiscovery.FindHosts()
                    .Where(HostDiscovery.IsExplorerHost)
                    .ToList();
                IReadOnlyList<TaskbarHostInfo> selected = HostDiscovery.SelectForMonitor(currentHosts, monitor);
                if (selected.Count == 0)
                {
                    report.Add(new CheckEntry(scenario, "Skenario", CheckStatus.Skipped,
                        "Tidak ada host taskbar pada pilihan layar ini."));
                    continue;
                }
                PanelHarness? harness = null;
                try
                {
                    harness = new PanelHarness(mode, monitor, () => { });
                    IReadOnlyList<CheckEntry> entries = await AttachChecks.RunAsync(
                        scenario, mode, monitor, harness, currentHosts, selected, report);
                    foreach (CheckEntry entry in entries) report.Add(entry);
                    bool hasPanel = harness.FindPanelWindows(currentHosts).Any(window =>
                        selected.Any(host => host.Handle == window.Host));
                    if (hasPanel)
                    {
                        IReadOnlyList<CheckEntry> interactionEntries = await InteractionChecks.RunAsync(
                            scenario, harness, selected, options.OutputDirectory);
                        foreach (CheckEntry entry in interactionEntries) report.Add(entry);
                        if (NativeMethods.FindLivePreviewWindow() != IntPtr.Zero &&
                            !await InteractionChecks.TryRecoverPeekAsync())
                        {
                            report.Add(new CheckEntry(scenario, "Desktop bersih", CheckStatus.NeedsReview,
                                $"Peek masih aktif setelah interaksi: {NativeMethods.DescribePeekState()}; " +
                                "skenario berikutnya tetap dilanjutkan dengan pemulihan ulang."));
                        }
                        if (restartRequested && restartConfirmed && !restartHandled)
                        {
                            IReadOnlyList<CheckEntry> restartEntries = await ExplorerRestartCheck.RunAsync(
                                scenario, harness, currentHosts, options.OutputDirectory, true);
                            foreach (CheckEntry entry in restartEntries) report.Add(entry);
                            restartHandled = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    report.Add(new CheckEntry(scenario, "Skenario berjalan", CheckStatus.Fail,
                        $"Kesalahan saat menjalankan skenario: {ex.GetType().Name}: {DescribeException(ex)}"));
                }
                finally
                {
                    harness?.Dispose();
                }
            }
        }

        if (restartRequested && restartConfirmed && !restartHandled)
        {
            report.Add(new CheckEntry("Umum", "Restart Explorer", CheckStatus.Skipped,
                "Tidak ada panel terpasang untuk diuji."));
        }
        AppendTaskbarLogTail(report);
    }

    private static void AppendTaskbarLogTail(SmokeReport report)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PrayerAutomation", "prayer_automation.log");
            if (!File.Exists(path))
            {
                report.Add(new CheckEntry("Umum", "Log aplikasi taskbar", CheckStatus.NeedsReview,
                    "Log aplikasi tidak ditemukan di %LOCALAPPDATA%\\PrayerAutomation."));
                return;
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var matches = new Queue<string>();
            while (reader.ReadLine() is string line)
            {
                if (!line.Contains("[taskbar", StringComparison.OrdinalIgnoreCase)) continue;
                matches.Enqueue(line.Length > 220 ? line[..220] + "..." : line);
                if (matches.Count > 25) matches.Dequeue();
            }
            report.Add(new CheckEntry("Umum", "Log aplikasi taskbar", CheckStatus.NeedsReview,
                matches.Count == 0
                    ? "Tidak ada baris log taskbar."
                    : string.Join(" | ", matches)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            report.Add(new CheckEntry("Umum", "Log aplikasi taskbar", CheckStatus.NeedsReview,
                $"Log aplikasi tidak dapat dibaca: {ex.GetType().Name}."));
        }
    }

    private static bool WriteReport(SmokeReport report)
    {
        try
        {
            report.Write();
            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Gagal menulis laporan ke {report.OutputDirectory}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static string DescribeException(Exception ex)
    {
        string message = ex.Message;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
            message = message.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return message;
    }

    private static void TryOpenReport(SmokeReport report, SmokeOptions options)
    {
        if (options.ReadOnlyMode || options.NoOpen) return;
        try
        {
            Process.Start(new ProcessStartInfo(report.HtmlPath) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Browser launch failure must not change the harness exit code.
        }
    }

    private static void CollectEnvironment(SmokeReport report, bool dpiReady)
    {
        Version windows = NativeMethods.GetWindowsVersion();
        report.AddEnvironment($"Windows: {windows.Major}.{windows.Minor} build {windows.Build}");
        report.AddEnvironment(
            $"Proses: {RuntimeInformation.ProcessArchitecture}, {(Environment.Is64BitProcess ? "64" : "32")}-bit");
        report.AddEnvironment(dpiReady
            ? "DPI awareness: Per-Monitor V2 aktif"
            : "DPI awareness: Per-Monitor V2 tidak tersedia");

        IReadOnlyList<NativeMethods.MonitorDetails> monitors = NativeMethods.GetMonitors();
        for (int index = 0; index < monitors.Count; index++)
        {
            NativeMethods.MonitorDetails monitor = monitors[index];
            int scale = (int)Math.Round(monitor.Dpi / 96.0 * 100);
            report.AddEnvironment(
                $"Monitor {index + 1}: {monitor.Width}x{monitor.Height} di ({monitor.Left},{monitor.Top}), " +
                $"{(monitor.IsPrimary ? "utama" : "sekunder")}, DPI {monitor.Dpi} ({scale}%), {monitor.DeviceName}");
        }
        if (monitors.Count == 0)
            report.AddEnvironment("Monitor: tidak terdeteksi");
    }
}
