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

    private static Task RunAsync(SmokeReport report, SmokeOptions options, bool dpiReady)
    {
        CollectEnvironment(report, dpiReady);
        report.Add(dpiReady
            ? new CheckEntry("Lingkungan", "DPI Per-Monitor V2", CheckStatus.Pass,
                "Proses berjalan dengan DPI awareness Per-Monitor V2.")
            : new CheckEntry("Lingkungan", "DPI Per-Monitor V2", CheckStatus.Fail,
                "DPI awareness Per-Monitor V2 tidak dapat diaktifkan; uji visual dihentikan."));
        return Task.CompletedTask;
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
