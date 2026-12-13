namespace System.Windows.Threading;

/// <summary>
/// Minimal dispatcher-timer surface used by the host-runnable policy smoke.
/// The smoke exercises scheduler state transitions without starting a WPF timer.
/// </summary>
internal enum DispatcherPriority
{
    Background
}

/// <summary>Minimal test-only dispatcher timer used to compile the real scheduler off Windows.</summary>
internal sealed class DispatcherTimer
{
    internal DispatcherTimer(DispatcherPriority priority)
    {
        Priority = priority;
    }

    internal DispatcherPriority Priority { get; }

    internal TimeSpan Interval { get; set; }

    internal bool IsEnabled { get; private set; }

    internal event EventHandler? Tick;

    internal void Start() => IsEnabled = true;

    internal void Stop() => IsEnabled = false;
}
