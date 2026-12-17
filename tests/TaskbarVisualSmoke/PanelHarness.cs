extern alias ProductUi;

using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using Expression = System.Linq.Expressions.Expression;
using ParameterExpression = System.Linq.Expressions.ParameterExpression;

/// <summary>Snapshot of one panel window owned by the harness process.</summary>
internal sealed record PanelWindow(
    IntPtr Handle,
    IntPtr Host,
    bool IsEmbedded,
    bool IsOverlay,
    Rect Bounds,
    uint Style,
    uint ExStyle,
    int Dpi);

/// <summary>Product status strings read from the UI assembly without adding product test APIs.</summary>
internal static class ProductStatusText
{
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type SupportType =
        typeof(ProductUi::PrayerAutomation.UI.App).Assembly.GetType(
            "PrayerAutomation.UI.TaskbarWidgetSupport", throwOnError: true)!;

    internal static string MissingHost { get; } = Read("MissingHostStatus");
    internal static string EmbeddedUnavailable { get; } = Read("EmbeddedUnavailableStatus");
    internal static string EmbeddedFallback { get; } = Read("EmbeddedFallbackStatus");
    internal static string OverlayUnavailable { get; } = Read("OverlayUnavailableStatus");

    private static string Read(string fieldName) =>
        SupportType.GetField(fieldName, StaticMembers)?.GetRawConstantValue() as string ?? "";
}

/// <summary>Creates and inspects the production taskbar panel through reflection.</summary>
internal sealed class PanelHarness : IDisposable
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string PanelTitlePrefix = "PrayerAutomation.TaskbarCountdown";
    private readonly object _panel;
    private readonly PropertyInfo _rendererModeProperty;
    private readonly List<string> _statusMessages = [];
    private readonly object _statusGate = new();
    private readonly List<(DateTimeOffset At, string Context, string Message)> _diagnostics = [];
    private readonly object _diagnosticGate = new();
    private readonly Action _openDetail;
    private string _rendererMode = "";
    private int _openDetailCount;
    private bool _disposed;

    /// <summary>Initializes the panel in the given host and monitor mode.</summary>
    /// <param name="hostMode">Configured host mode token.</param>
    /// <param name="monitorMode">Configured monitor mode token.</param>
    /// <param name="openDetail">Callback invoked when the panel is clicked.</param>
    internal PanelHarness(string hostMode, string monitorMode, Action openDetail)
    {
        _openDetail = openDetail;
        Assembly assembly = typeof(ProductUi::PrayerAutomation.UI.App).Assembly;
        Type panelType = assembly.GetType("PrayerAutomation.UI.TaskbarCountdownPanel", throwOnError: true)!;
        Type settingsType = assembly.GetType("PrayerAutomation.UI.AppSettings", throwOnError: true)!;
        object settings = Activator.CreateInstance(settingsType, nonPublic: true)!;
        SetProperty(settings, "TaskbarWidgetHostMode", hostMode);
        SetProperty(settings, "TaskbarWidgetMonitorMode", monitorMode);

        Action<string> statusSink = message =>
        {
            lock (_statusGate) _statusMessages.Add(message);
        };
        ConstructorInfo constructor = panelType.GetConstructors(InstanceMembers)
            .Single(candidate =>
            {
                ParameterInfo[] parameters = candidate.GetParameters();
                return parameters.Length == 9 &&
                    parameters[0].ParameterType == settingsType &&
                    parameters[1].ParameterType == typeof(Action) &&
                    parameters[2].ParameterType == typeof(Action<string>);
            });
        Type diagnosticType = assembly.GetType("PrayerAutomation.UI.TaskbarDiagnosticEvent", throwOnError: true)!;
        ParameterExpression diagnosticParameter = Expression.Parameter(diagnosticType, "diagnostic");
        MethodInfo recordMethod = typeof(PanelHarness).GetMethod(
            nameof(RecordDiagnostic), InstanceMembers)
            ?? throw new MissingMemberException(nameof(PanelHarness), nameof(RecordDiagnostic));
        Delegate diagnosticSink = Expression.Lambda(
            typeof(Action<>).MakeGenericType(diagnosticType),
            Expression.Call(Expression.Constant(this), recordMethod,
                Expression.Convert(diagnosticParameter, typeof(object))),
            diagnosticParameter).Compile();
        try
        {
            _panel = constructor.Invoke(
                [settings, (Action)HandleOpenDetail, statusSink, null, null, null, true, null, diagnosticSink]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
        _rendererModeProperty = panelType.GetProperty("RendererMode", InstanceMembers)
            ?? throw new MissingMemberException(panelType.FullName, "RendererMode");
        RefreshRendererMode();
    }

    /// <summary>Gets the active renderer mode reported by the production panel.</summary>
    internal string RendererMode => _rendererMode;
    /// <summary>Gets how many times the Detail callback was invoked.</summary>
    internal int OpenDetailCount => _openDetailCount;
    /// <summary>Gets a snapshot of status strings published by the panel.</summary>
    internal IReadOnlyList<string> StatusMessages
    {
        get { lock (_statusGate) return _statusMessages.ToList(); }
    }

    private void RecordDiagnostic(object diagnostic)
    {
        Type type = diagnostic.GetType();
        string context = type.GetProperty("Context")?.GetValue(diagnostic) as string ?? "taskbar";
        string message = type.GetProperty("Message")?.GetValue(diagnostic) as string ?? "";
        lock (_diagnosticGate)
        {
            _diagnostics.Add((DateTimeOffset.Now, context, message));
            if (_diagnostics.Count > 400)
                _diagnostics.RemoveRange(0, _diagnostics.Count - 400);
        }
    }

    /// <summary>Returns the latest distinct panel diagnostic events for failure details.</summary>
    /// <param name="maxLines">Maximum number of distinct events to include.</param>
    /// <returns>Chronological event summary, or "belum ada" when nothing was published.</returns>
    internal string RecentDiagnostics(int maxLines)
    {
        List<(DateTimeOffset At, string Context, string Message)> snapshot;
        lock (_diagnosticGate) snapshot = _diagnostics.ToList();
        var selected = new List<(DateTimeOffset At, string Context, string Message)>();
        for (int index = snapshot.Count - 1; index >= 0 && selected.Count < maxLines; index--)
        {
            var candidate = snapshot[index];
            if (selected.Any(item => item.Context == candidate.Context && item.Message == candidate.Message))
                continue;
            selected.Add(candidate);
        }
        if (selected.Count == 0) return "belum ada";
        selected.Reverse();
        return string.Join("; ", selected.Select(item =>
            $"{item.At:HH:mm:ss.fff} {item.Context}: {item.Message}"));
    }

    /// <summary>Describes panel-related windows owned by this process for missing-panel diagnostics.</summary>
    /// <param name="hosts">Taskbar hosts whose child windows are also inspected.</param>
    /// <returns>Compact window descriptions, or "tidak ada".</returns>
    internal string DescribeOwnWindows(IReadOnlyList<TaskbarHostInfo> hosts)
    {
        var descriptions = new List<string>();
        var seen = new HashSet<IntPtr>();
        uint processId = (uint)Environment.ProcessId;
        void Describe(IntPtr window)
        {
            if (!seen.Add(window) || descriptions.Count >= 8) return;
            NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
            if (ownerPid != processId) return;
            string title = NativeMethods.GetWindowTitle(window);
            string className = NativeMethods.GetWindowClassName(window);
            if (!title.StartsWith(PanelTitlePrefix, StringComparison.Ordinal) &&
                !className.StartsWith("HwndWrapper", StringComparison.Ordinal)) return;
            descriptions.Add(
                $"0x{window.ToInt64():X} '{title}' kelas '{className}' " +
                $"style 0x{NativeMethods.GetWindowStyle(window):X8} ex 0x{NativeMethods.GetWindowExStyle(window):X8} " +
                $"terlihat={NativeMethods.IsWindowVisible(window)} " +
                $"root=0x{NativeMethods.GetAncestor(window, 2).ToInt64():X} " +
                $"owner=0x{NativeMethods.GetOwner(window).ToInt64():X}");
        }
        NativeMethods.EnumWindows((window, _) =>
        {
            Describe(window);
            return descriptions.Count < 8;
        }, IntPtr.Zero);
        foreach (TaskbarHostInfo host in hosts)
        {
            if (descriptions.Count >= 8) break;
            NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
            {
                Describe(window);
                return descriptions.Count < 8;
            }, IntPtr.Zero);
        }
        return descriptions.Count == 0 ? "tidak ada" : string.Join(" | ", descriptions);
    }

    private void HandleOpenDetail()
    {
        Interlocked.Increment(ref _openDetailCount);
        _openDetail();
    }

    /// <summary>Re-reads the production renderer mode property.</summary>
    internal void RefreshRendererMode()
    {
        _rendererMode = _rendererModeProperty.GetValue(_panel) as string ?? "";
    }

    /// <summary>Finds panel windows attached to the supplied taskbar hosts.</summary>
    /// <param name="hosts">Taskbar hosts to search under and match against.</param>
    /// <returns>Panel window snapshots in discovery order.</returns>
    internal IReadOnlyList<PanelWindow> FindPanelWindows(IReadOnlyList<TaskbarHostInfo> hosts)
    {
        var windows = new List<PanelWindow>();
        var seen = new HashSet<IntPtr>();
        var hostHandles = hosts.Select(host => host.Handle).ToHashSet();
        uint processId = (uint)Environment.ProcessId;

        NativeMethods.EnumWindows((window, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
            if (ownerPid != processId || !seen.Add(window)) return true;
            if (!NativeMethods.GetWindowTitle(window).StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) return true;
            if (NativeMethods.GetAncestor(window, 2) != window) return true;
            if (!NativeMethods.TryGetWindowRect(window, out Rect bounds)) return true;
            IntPtr owner = NativeMethods.GetOwner(window);
            IntPtr host = hostHandles.Contains(owner) ? owner : MatchHost(hosts, bounds);
            uint style = NativeMethods.GetWindowStyle(window);
            uint exStyle = NativeMethods.GetWindowExStyle(window);
            windows.Add(new PanelWindow(
                window,
                host,
                IsEmbedded: (style & 0x40000000) != 0,
                IsOverlay: (style & 0x80000000) != 0,
                bounds,
                style,
                exStyle,
                (int)NativeMethods.GetDpiForWindow(window)));
            return true;
        }, IntPtr.Zero);

        foreach (TaskbarHostInfo host in hosts)
        {
            NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
            {
                NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
                if (ownerPid != processId || !seen.Add(window)) return true;
                if (NativeMethods.GetParent(window) != host.Handle) return true;
                if (!NativeMethods.GetWindowTitle(window).StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) return true;
                if (!NativeMethods.TryGetWindowRect(window, out Rect bounds)) return true;
                uint style = NativeMethods.GetWindowStyle(window);
                uint exStyle = NativeMethods.GetWindowExStyle(window);
                windows.Add(new PanelWindow(
                    window,
                    host.Handle,
                    IsEmbedded: true,
                    IsOverlay: false,
                    bounds,
                    style,
                    exStyle,
                    (int)NativeMethods.GetDpiForWindow(window)));
                return true;
            }, IntPtr.Zero);
        }
        return windows;
    }

    private static IntPtr MatchHost(IReadOnlyList<TaskbarHostInfo> hosts, Rect panelBounds)
    {
        if (hosts.Count == 0) return IntPtr.Zero;
        double centerX = panelBounds.Left + panelBounds.Width / 2;
        double centerY = panelBounds.Top + panelBounds.Height / 2;
        foreach (TaskbarHostInfo host in hosts)
        {
            if (host.Bounds.Contains(new Point(centerX, centerY))) return host.Handle;
        }
        return hosts
            .OrderBy(host => DistanceSquared(host.Bounds, centerX, centerY))
            .First()
            .Handle;
    }

    private static double DistanceSquared(Rect rect, double x, double y)
    {
        double nearestX = Math.Clamp(x, rect.Left, rect.Right);
        double nearestY = Math.Clamp(y, rect.Top, rect.Bottom);
        double dx = x - nearestX;
        double dy = y - nearestY;
        return dx * dx + dy * dy;
    }

    private static void SetProperty(object target, string name, object value)
    {
        PropertyInfo property = target.GetType().GetProperty(name, InstanceMembers)
            ?? throw new MissingMemberException(target.GetType().FullName, name);
        property.SetValue(target, value);
    }

    /// <summary>Disposes the production panel and its taskbar windows.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_panel is IDisposable disposable)
            disposable.Dispose();
        else
            _panel.GetType().GetMethod("Dispose", InstanceMembers)?.Invoke(_panel, null);
    }
}
