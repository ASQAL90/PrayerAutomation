using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Threading;

namespace PrayerAutomation.UI;

/// <summary>Watches one taskbar host's UI Automation subtree for layout-structure changes.</summary>
internal sealed class TaskbarStructureWatch : IDisposable
{
    private readonly AutomationElement _root;
    private readonly Dispatcher _dispatcher;
    private readonly Action _onChanged;
    private readonly StructureChangedEventHandler _handler;
    private bool _disposed;

    private TaskbarStructureWatch(AutomationElement root, Dispatcher dispatcher, Action onChanged)
    {
        _root = root;
        _dispatcher = dispatcher;
        _onChanged = onChanged;
        _handler = OnStructureChanged;
    }

    /// <summary>Subscribes to structure changes under a taskbar host, or returns null when unavailable.</summary>
    /// <param name="host">Validated taskbar host window.</param>
    /// <param name="dispatcher">Dispatcher that owns the renderer.</param>
    /// <param name="onChanged">Callback invoked on the dispatcher after a taskbar structure change.</param>
    /// <returns>The active watch, or null when UI Automation is unavailable.</returns>
    internal static TaskbarStructureWatch? TryAttach(IntPtr host, Dispatcher dispatcher, Action onChanged)
    {
        if (!OperatingSystem.IsWindows() || host == IntPtr.Zero) return null;
        try
        {
            AutomationElement root = AutomationElement.FromHandle(host);
            if (root is null) return null;
            var watch = new TaskbarStructureWatch(root, dispatcher, onChanged);
            Automation.AddStructureChangedEventHandler(root, TreeScope.Subtree, watch._handler);
            return watch;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or
            InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Attaches the UI Automation structure watch off the UI thread and reports it on the dispatcher.</summary>
    /// <param name="host">Validated taskbar host window.</param>
    /// <param name="dispatcher">Dispatcher that owns the renderer.</param>
    /// <param name="onChanged">Callback invoked on the dispatcher after a structure change.</param>
    /// <param name="onAttached">Receives the watch on the dispatcher, or null when unavailable.</param>
    internal static void AttachWhenReady(IntPtr host, Dispatcher dispatcher, Action onChanged,
        Action<TaskbarStructureWatch?> onAttached)
    {
        _ = Task.Run(() =>
        {
            TaskbarStructureWatch? watch = TryAttach(host, dispatcher, onChanged);
            try
            {
                dispatcher.BeginInvoke(new Action(() => onAttached(watch)));
            }
            catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
            {
                watch?.Dispose();
            }
        });
    }

    private void OnStructureChanged(object sender, StructureChangedEventArgs e)
    {
        if (_disposed) return;
        try
        {
            if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;
            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_disposed) _onChanged();
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
    }

    /// <summary>Removes the UI Automation handler off the UI thread within a bounded budget.</summary>
    /// <remarks>
    /// Explorer's UI thread can be inside a modal menu loop while the app exits, so a
    /// synchronous cross-process UIA unsubscribe on that thread can block shutdown forever.
    /// The removal runs on a worker thread and is abandoned when the budget expires; the
    /// process then exits without waiting for Explorer to answer.
    /// </remarks>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        TaskbarPanelPolicy.RunCleanupWithTimeout(
            () =>
            {
                try
                {
                    Automation.RemoveStructureChangedEventHandler(_root, _handler);
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or
                    InvalidOperationException or ArgumentException)
                {
                }
            },
            TaskbarPanelPolicy.UiaCleanupTimeout,
            ex => AppLogger.Write("taskbar.structure-watch.dispose", ex));
    }
}
