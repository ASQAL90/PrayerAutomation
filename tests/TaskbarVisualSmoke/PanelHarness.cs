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
    int Dpi)
{
    /// <summary>Gets the immediate parent window handle (zero for top-level windows).</summary>
    internal IntPtr Parent { get; init; }
    /// <summary>Gets the root ancestor window handle.</summary>
    internal IntPtr Root { get; init; }
    /// <summary>Gets the current window title.</summary>
    internal string Title { get; init; } = "";
}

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
    private readonly Dictionary<IntPtr, IntPtr> _knownPanels = [];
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
    /// <param name="hosts">Taskbar hosts included in the diagnostic context.</param>
    /// <returns>Compact window descriptions, or "tidak ada".</returns>
    internal string DescribeOwnWindows(IReadOnlyList<TaskbarHostInfo> hosts)
    {
        var descriptions = new List<string>();
        var seen = new HashSet<IntPtr>();
        uint processId = (uint)Environment.ProcessId;
        void Describe(IntPtr window)
        {
            if (descriptions.Count >= 12 || !seen.Add(window)) return;
            NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
            if (ownerPid != processId) return;
            string title = NativeMethods.GetWindowTitle(window);
            string className = NativeMethods.GetWindowClassName(window);
            if (!title.StartsWith(PanelTitlePrefix, StringComparison.Ordinal) &&
                !className.StartsWith("HwndWrapper", StringComparison.Ordinal) &&
                !_knownPanels.ContainsKey(window)) return;
            string bounds = NativeMethods.TryGetWindowRect(window, out Rect rect)
                ? $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0})"
                : "rect=tidak terbaca";
            descriptions.Add(
                $"0x{window.ToInt64():X} '{title}' kelas '{className}' " +
                $"style 0x{NativeMethods.GetWindowStyle(window):X8} ex 0x{NativeMethods.GetWindowExStyle(window):X8} " +
                $"terlihat={NativeMethods.IsWindowVisible(window)} " +
                $"parent=0x{NativeMethods.GetParent(window).ToInt64():X} " +
                $"root=0x{NativeMethods.GetAncestor(window, 2).ToInt64():X} " +
                $"owner=0x{NativeMethods.GetOwner(window).ToInt64():X} {bounds}");
        }
        // Walk every top-level window's subtree so a panel reparented outside
        // the taskbar during a shell flyout is still found in failure details.
        // FindWindowEx-based enumeration also sees shell windows in higher z-bands.
        foreach (IntPtr window in NativeMethods.EnumerateTopLevelWindows())
        {
            if (descriptions.Count >= 12) break;
            Describe(window);
            if (descriptions.Count < 12)
            {
                NativeMethods.EnumChildWindows(window, (child, _) =>
                {
                    Describe(child);
                    return descriptions.Count < 12;
                }, IntPtr.Zero);
            }
        }
        foreach (TaskbarHostInfo host in hosts)
        {
            if (descriptions.Count >= 12) break;
            NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
            {
                Describe(window);
                return descriptions.Count < 12;
            }, IntPtr.Zero);
        }
        return descriptions.Count == 0 ? "tidak ada" : string.Join(" | ", descriptions);
    }

    /// <summary>Describes the panel handles currently known to the production renderers.</summary>
    /// <returns>Compact renderer and handle state, or an error marker.</returns>
    internal string DescribeRendererState()
    {
        try
        {
            FieldInfo? registryField = _panel.GetType().GetField("_renderers", InstanceMembers);
            object? registry = registryField?.GetValue(_panel);
            PropertyInfo? renderersProperty = registry?.GetType().GetProperty("Renderers", InstanceMembers);
            if (renderersProperty?.GetValue(registry) is not System.Collections.IEnumerable renderers)
                return "renderer tidak terbaca";
            var parts = new List<string>();
            foreach (object renderer in renderers)
            {
                Type rendererType = renderer.GetType();
                IntPtr host = rendererType.GetField("_host", InstanceMembers)?.GetValue(renderer) is IntPtr hostValue
                    ? hostValue : IntPtr.Zero;
                object? active = rendererType.GetField("_renderer", InstanceMembers)?.GetValue(renderer);
                string kind = active?.GetType().GetProperty("Kind", InstanceMembers)?.GetValue(active)?.ToString() ?? "none";
                IntPtr panel = active?.GetType().GetProperty("PanelHandle", InstanceMembers)?.GetValue(active) is IntPtr panelValue
                    ? panelValue : IntPtr.Zero;
                string panelDetail = "panel=0";
                if (panel != IntPtr.Zero)
                {
                    bool exists = NativeMethods.IsWindow(panel);
                    panelDetail = exists
                        ? $"panel=0x{panel.ToInt64():X} ada judul='{NativeMethods.GetWindowTitle(panel)}' " +
                          $"kelas='{NativeMethods.GetWindowClassName(panel)}' parent=0x{NativeMethods.GetParent(panel).ToInt64():X} " +
                          $"root=0x{NativeMethods.GetAncestor(panel, 2).ToInt64():X} " +
                          $"terlihat={NativeMethods.IsWindowVisible(panel)}"
                        : $"panel=0x{panel.ToInt64():X} sudah tidak ada";
                }
                parts.Add($"host=0x{host.ToInt64():X} valid={NativeMethods.IsWindow(host)} " +
                    $"terlihat={NativeMethods.IsWindowVisible(host)} kind={kind} {panelDetail}");
            }
            string currentHosts = string.Join(",", HostDiscovery.FindHosts().Select(host =>
                $"0x{host.Handle.ToInt64():X} {host.ClassName}"));
            return parts.Count == 0
                ? $"renderer=none host saat ini=[{currentHosts}]"
                : $"{string.Join(" | ", parts)}; host saat ini=[{currentHosts}]";
        }
        catch (Exception ex)
        {
            return $"renderer tidak terbaca: {ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>Returns a short lightweight description of previously observed panel handles.</summary>
    /// <returns>Known handle state, or a marker when no panel was observed yet.</returns>
    internal string DescribeKnownPanels()
    {
        if (_knownPanels.Count == 0) return "panel belum pernah ditemukan";
        var parts = new List<string>();
        foreach ((IntPtr handle, IntPtr host) in _knownPanels.ToArray())
        {
            if (!NativeMethods.IsWindow(handle))
            {
                parts.Add($"0x{handle.ToInt64():X} untuk host 0x{host.ToInt64():X} sudah tidak ada");
                continue;
            }
            string title = NativeMethods.GetWindowTitle(handle);
            string className = NativeMethods.GetWindowClassName(handle);
            string bounds = NativeMethods.TryGetWindowRect(handle, out Rect rect)
                ? $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0})"
                : "rect=tidak terbaca";
            parts.Add($"0x{handle.ToInt64():X} untuk host 0x{host.ToInt64():X} ada " +
                $"judul='{title}' kelas='{className}' parent=0x{NativeMethods.GetParent(handle).ToInt64():X} " +
                $"root=0x{NativeMethods.GetAncestor(handle, 2).ToInt64():X} " +
                $"terlihat={NativeMethods.IsWindowVisible(handle)} {bounds}");
        }
        return string.Join(" | ", parts);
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

        void TryAdd(IntPtr window, IntPtr hostHint, bool requireTitle)
        {
            if (!seen.Add(window)) return;
            NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
            if (ownerPid != processId) return;
            string title = NativeMethods.GetWindowTitle(window);
            if (requireTitle && !title.StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) return;
            if (!NativeMethods.TryGetWindowRect(window, out Rect bounds)) return;
            IntPtr owner = NativeMethods.GetOwner(window);
            IntPtr parent = NativeMethods.GetParent(window);
            IntPtr root = NativeMethods.GetAncestor(window, 2);
            IntPtr host = hostHint != IntPtr.Zero && hostHandles.Contains(hostHint) ? hostHint : IntPtr.Zero;
            if (host == IntPtr.Zero && hostHandles.Contains(owner)) host = owner;
            if (host == IntPtr.Zero && hostHandles.Contains(root)) host = root;
            if (host == IntPtr.Zero) host = MatchHost(hosts, bounds);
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
                (int)NativeMethods.GetDpiForWindow(window))
            {
                Parent = parent,
                Root = root,
                Title = title
            });
            if (host != IntPtr.Zero) _knownPanels[window] = host;
        }

        foreach (IntPtr window in NativeMethods.EnumerateTopLevelWindows())
        {
            NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
            if (ownerPid != processId) continue;
            if (NativeMethods.GetAncestor(window, 2) != window) continue;
            if (!NativeMethods.GetWindowTitle(window).StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) continue;
            TryAdd(window, IntPtr.Zero, requireTitle: true);
        }

        foreach (TaskbarHostInfo host in hosts)
        {
            NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
            {
                NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
                if (ownerPid != processId) return true;
                if (!NativeMethods.GetWindowTitle(window).StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) return true;
                TryAdd(window, host.Handle, requireTitle: true);
                return true;
            }, IntPtr.Zero);
        }

        // Keep tracking panel handles already proven to belong to this harness.
        // Windows shell transitions can temporarily hide a child from the usual
        // host-subtree enumeration even while the window is still painted.
        foreach ((IntPtr handle, IntPtr previousHost) in _knownPanels.ToArray())
        {
            if (seen.Contains(handle) || !NativeMethods.IsWindow(handle)) continue;
            TryAdd(handle, previousHost, requireTitle: false);
        }

        // Last resort: scan subtrees outside the expected taskbar hosts. A shell
        // transition can reparent the panel's HWND into another shell window.
        bool missingForHost = hosts.Any(host => !windows.Any(window =>
            window.Host == host.Handle && NativeMethods.IsWindowDisplayed(window.Handle)));
        if (missingForHost)
        {
            var processNames = new Dictionary<uint, string>();
            foreach (IntPtr top in NativeMethods.EnumerateTopLevelWindows())
            {
                NativeMethods.GetWindowThreadProcessId(top, out uint topPid);
                if (topPid != processId && !IsExplorerProcess(topPid, processNames)) continue;
                NativeMethods.EnumChildWindows(top, (window, _) =>
                {
                    if (seen.Contains(window)) return true;
                    NativeMethods.GetWindowThreadProcessId(window, out uint ownerPid);
                    if (ownerPid != processId) return true;
                    if (!NativeMethods.GetWindowTitle(window).StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) return true;
                    TryAdd(window, IntPtr.Zero, requireTitle: true);
                    return true;
                }, IntPtr.Zero);
            }
        }

        foreach (IntPtr stale in _knownPanels.Keys.Where(handle => !NativeMethods.IsWindow(handle)).ToList())
            _knownPanels.Remove(stale);
        return windows;
    }

    private static bool IsExplorerProcess(uint processId, Dictionary<uint, string> processNames)
    {
        if (!processNames.TryGetValue(processId, out string? processName))
        {
            try { processName = System.Diagnostics.Process.GetProcessById((int)processId).ProcessName; }
            catch (ArgumentException) { processName = ""; }
            processNames[processId] = processName;
        }
        return string.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase);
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
