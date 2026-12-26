// Compile the real harness entry point and options without WPF, Shell, native input, or browser I/O.
global using Process = FakeProcess;

internal static class Fixture
{
    internal static bool DpiReady, SampleFails, StartAllBackFails, ReportFails;
    internal static int Samples, StartAllBackSamples, Reports, KeyCleanupCalls, BrowserCalls;

    internal static void Reset(bool dpiReady, bool sampleFails, bool reportFails, bool startAllBackFails = false)
    {
        (DpiReady, SampleFails, StartAllBackFails, ReportFails) = (dpiReady, sampleFails, startAllBackFails, reportFails);
        Samples = StartAllBackSamples = Reports = KeyCleanupCalls = BrowserCalls = 0;
    }
}

namespace System.Windows
{
    internal enum ShutdownMode { OnExplicitShutdown }

    internal sealed class Application
    {
        private bool _shutdown;
        internal ShutdownMode ShutdownMode { get; init; }
        internal event EventHandler? Startup;
        internal void Run()
        {
            // All fixture awaits complete synchronously; fail if that stops being true.
            Startup?.Invoke(this, EventArgs.Empty);
            if (!_shutdown) throw new InvalidOperationException("Fixture startup did not shut down synchronously.");
        }
        internal void Shutdown() => _shutdown = true;
    }
}

internal static class FakeProcess
{
    internal static void Start(System.Diagnostics.ProcessStartInfo _) => Fixture.BrowserCalls++;
}

internal static class NativeMethods
{
    internal sealed record MonitorDetails(int Width, int Height, int Left, int Top, bool IsPrimary, int Dpi, string DeviceName);
    internal static bool TryEnablePerMonitorV2() => Fixture.DpiReady;
    internal static Version GetWindowsVersion() => new(10, 0, 26100);
    internal static IReadOnlyList<MonitorDetails> GetMonitors() => [];
    internal static IntPtr FindLivePreviewWindow() => throw Unexpected();
    internal static string DescribePeekState() => throw Unexpected();
    internal static InvalidOperationException Unexpected() => new("Interactive desktop work is outside the fixture.");
}

internal enum CheckStatus { Pass, Fail, Skipped }
internal sealed record CheckEntry(string Scenario, string Name, CheckStatus Status, string Detail);
internal sealed class SmokeReport(string output)
{
    private int _failures;
    internal bool EnvironmentUnsupported { get; set; }
    internal string OutputDirectory => System.IO.Path.GetFileName(output);
    internal string HtmlPath => "fixture/Report.html";
    internal int ExitCode => EnvironmentUnsupported ? 3 : _failures == 0 ? 0 : 2;
    internal void AddEnvironment(string _) { }
    internal void Add(CheckEntry entry) { if (entry.Status == CheckStatus.Fail) _failures++; }
    internal void Write()
    {
        Fixture.Reports++;
        if (Fixture.ReportFails) throw new IOException("synthetic report exception");
    }
}

internal static class OccupancySampler
{
    internal static Task RunAsync(SmokeReport _, int seconds)
    {
        Fixture.Samples++;
        if (seconds is not (5 or 60)) throw new InvalidOperationException("Unexpected fixture interval.");
        return Fixture.SampleFails ? Task.FromException(new IOException("synthetic sampler exception")) : Task.CompletedTask;
    }
}

internal sealed record TaskbarHostInfo(IntPtr Handle);
internal static class StartAllBackSampler
{
    internal static Task RunAsync(SmokeReport _, int seconds)
    {
        Fixture.StartAllBackSamples++;
        if (seconds is not (5 or 120)) throw new InvalidOperationException("Unexpected fixture interval.");
        return Fixture.StartAllBackFails ? Task.FromException(new IOException("synthetic startallback exception")) : Task.CompletedTask;
    }
}
internal static class HostDiscovery
{
    internal static IReadOnlyList<TaskbarHostInfo> FindHosts() => [];
    internal static bool IsExplorerHost(TaskbarHostInfo _) => throw NativeMethods.Unexpected();
    internal static IReadOnlyList<TaskbarHostInfo> SelectForMonitor(IReadOnlyList<TaskbarHostInfo> _, string monitor) => throw NativeMethods.Unexpected();
}

internal sealed class PanelHarness : IDisposable
{
    internal PanelHarness(string mode, string monitor, Action click) => throw NativeMethods.Unexpected();
    internal IReadOnlyList<(IntPtr Host, IntPtr Window)> FindPanelWindows(IReadOnlyList<TaskbarHostInfo> _) => throw NativeMethods.Unexpected();
    public void Dispose() => throw NativeMethods.Unexpected();
}

internal static class AttachChecks
{
    internal static Task<IReadOnlyList<CheckEntry>> RunAsync(string scenario, string mode, string monitor,
        PanelHarness harness, IReadOnlyList<TaskbarHostInfo> current, IReadOnlyList<TaskbarHostInfo> selected, SmokeReport report) => throw NativeMethods.Unexpected();
}

internal static class ExplorerRestartCheck
{
    internal static Task<IReadOnlyList<CheckEntry>> RunAsync(string scenario, PanelHarness harness,
        IReadOnlyList<TaskbarHostInfo> current, string output, bool requested) => throw NativeMethods.Unexpected();
}

internal static class InteractionChecks
{
    internal static void ReleaseHeldKeysNow() => Fixture.KeyCleanupCalls++;
    internal static Task<bool> TryRecoverPeekAsync() => throw NativeMethods.Unexpected();
    internal static Task<IReadOnlyList<CheckEntry>> RunAsync(string scenario, PanelHarness harness,
        IReadOnlyList<TaskbarHostInfo> selected, string output) => throw NativeMethods.Unexpected();
}
