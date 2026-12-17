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
                report.Write();
                exitCode = report.ExitCode;
                Console.WriteLine($"Laporan: {report.HtmlPath}");
            }
            catch (Exception ex)
            {
                report.Add(new CheckEntry("Umum", "Harness berjalan", CheckStatus.Fail,
                    $"Kesalahan tak terduga: {ex.GetType().Name}: {ex.Message}"));
                report.Write();
                exitCode = report.ExitCode;
                Console.Error.WriteLine($"Kesalahan tak terduga: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                application.Shutdown();
            }
        };
        application.Run();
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
        List<TaskbarHostInfo> usable = discovered.Where(IsExplorerHost).ToList();
        report.AddEnvironment($"Host taskbar: {usable.Count} usable dari {discovered.Count} kandidat");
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

        Console.WriteLine("PERINGATAN: uji ini akan mensimulasikan Win+D, Win+S, Win+Tab, tombol Start, dan Peek. " +
            "Jangan menyentuh keyboard atau mouse. Tekan Enter untuk mulai (5 detik).");
        await Task.Delay(3000);

        foreach (string mode in modes)
        {
            foreach (string monitor in monitors)
            {
                string scenario = $"{mode}-{monitor}";
                IReadOnlyList<TaskbarHostInfo> selected = HostDiscovery.SelectForMonitor(usable, monitor);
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
                        scenario, mode, monitor, harness, usable, selected, report);
                    foreach (CheckEntry entry in entries) report.Add(entry);
                    bool hasPanel = harness.FindPanelWindows(usable).Any(window =>
                        selected.Any(host => host.Handle == window.Host));
                    if (hasPanel)
                    {
                        IReadOnlyList<CheckEntry> interactionEntries = await InteractionChecks.RunAsync(
                            scenario, harness, selected, options.OutputDirectory);
                        foreach (CheckEntry entry in interactionEntries) report.Add(entry);
                    }
                }
                catch (Exception ex)
                {
                    report.Add(new CheckEntry(scenario, "Skenario berjalan", CheckStatus.Fail,
                        $"Kesalahan saat menjalankan skenario: {ex.GetType().Name}: {ex.Message}"));
                }
                finally
                {
                    harness?.Dispose();
                }
            }
        }
    }

    private static bool IsExplorerHost(TaskbarHostInfo host)
    {
        string value = host.OwnerExecutable.Trim().Trim('"');
        int separator = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
        string fileName = separator >= 0 ? value[(separator + 1)..] : value;
        return string.Equals(fileName, "explorer.exe", StringComparison.OrdinalIgnoreCase);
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
