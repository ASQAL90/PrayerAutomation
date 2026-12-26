using System.Diagnostics;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Windows.Interop;
using System.Windows.Threading;

// Standalone renderer test. No App, startup, profile, Explorer input, or real UIA.
internal static class Program
{
    private static int _captures;
    private static TimeSpan _started;
    private static readonly Stopwatch Clock = new();

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1) throw new ArgumentException("Pass the exact AyoJamaah.dll to test.");
        var product = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        Type rendererType = product.GetType("PrayerAutomation.UI.TaskbarEmbeddedHostRenderer", true)!;
        var ctor = rendererType.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        var parameters = ctor.GetParameters();
        Type resultType = parameters[4].ParameterType;
        Type snapshotType = resultType.GenericTypeArguments[1].GenericTypeArguments[0];
        var parameter = Expression.Parameter(typeof(IntPtr));
        var factory = typeof(Program).GetMethod(nameof(StartCapture), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(snapshotType);
        Delegate capture = Expression.Lambda(resultType, Expression.Call(factory), parameter).Compile();
        Delegate onFailure = Expression.Lambda(parameters[7].ParameterType, Expression.Constant(false),
            parameters[7].ParameterType.GenericTypeArguments.Take(2).Select(t => Expression.Parameter(t))).Compile();
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var host = new HwndSource(new HwndSourceParameters("Inert.AyoJamaah.RevealTiming")
        { PositionX = -32000, PositionY = -32000, Width = 60, Height = 20, WindowStyle = unchecked((int)0x80000000) });
        if (host.Handle == IntPtr.Zero) throw new InvalidOperationException("Fixture host was not created.");
        var tick = rendererType.GetMethod("Tick")!;
        IDisposable NewRenderer() => (IDisposable)ctor.Invoke([host.Handle, (Action)(() => { }), null, null,
            capture, dispatcher, Activator.CreateInstance(parameters[6].ParameterType), onFailure, (Action)(() => { })]);

        int failures = 0;
        using (IDisposable renderer = NewRenderer())
        {
            Clock.Restart();
            tick.Invoke(renderer, null); // First attempt: debounce has not elapsed.
            Pump(dispatcher, 180);
            if (_captures != 0) { Console.WriteLine("FAIL: capture bypassed quiet period."); failures++; }
            Pump(dispatcher, 450); // No outer 500 ms tick and no subsequent host event.
            if (_captures != 1 || _started < TimeSpan.FromMilliseconds(200))
            {
                Console.WriteLine($"FAIL: quiet period elapsed without exactly one capture (count={_captures}).");
                failures++;
            }
            else Console.WriteLine($"PASS: quiet layout captured without outer tick ({_started.TotalMilliseconds:F0} ms).");
            tick.Invoke(renderer, null);
            Pump(dispatcher, 320);
            if (_captures > 1) { Console.WriteLine("FAIL: second capture started during in-flight capture."); failures++; }
        }
        int previous = _captures;
        var disposed = NewRenderer();
        tick.Invoke(disposed, null);
        disposed.Dispose();
        Pump(dispatcher, 450);
        if (_captures != previous) { Console.WriteLine("FAIL: capture started after renderer disposal."); failures++; }
        else Console.WriteLine("PASS: disposed renderer did not capture.");
        failures += CheckAutoHideGeometry(product);
        failures += CheckSecondaryTaskListOccupancy(product);
        return failures == 0 ? 0 : 1;
    }

    private static int CheckSecondaryTaskListOccupancy(Assembly product)
    {
        var layout = product.GetType("PrayerAutomation.UI.TaskbarPanelLayout", true)!;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var merge = layout.GetMethod("ResolveOccupancy", flags);
        var isContainer = layout.GetMethod("IsSecondaryTaskListContainer", flags);
        var findSlot = layout.GetMethod("FindSlot", flags)!;
        var host = new System.Windows.Rect(0, 0, 1920, 48);
        var container = new System.Windows.Rect(48, 0, 1872, 48);
        var toolbar = new System.Windows.Rect(0, 0, 158, 48);
        var realButton = new System.Windows.Rect(800, 4, 48, 40);
        var clock = new System.Windows.Rect(1850, 4, 70, 40);
        System.Windows.Rect[] native = [toolbar];
        System.Windows.Rect[] containers = [container];
        System.Windows.Rect[] buttons = [realButton];
        System.Windows.Rect[] controls = [realButton, clock];
        System.Windows.Rect[] empty = [];
        if (merge is null || isContainer is null)
        {
            object? oldSlot = findSlot.Invoke(null, [host.Width, host.Height, 1d, native.Concat(containers).Concat(controls).ToArray()]);
            Console.WriteLine(oldSlot is null
                ? "FAIL: full-width secondary task-list container masks verified free space."
                : "FAIL: missing task-list policy seam (fixture did not reproduce the slot rejection).");
            return 1;
        }
        var status = merge.GetParameters()[5].ParameterType;
        IReadOnlyList<System.Windows.Rect> Occupied(System.Windows.Rect[] ordinary, System.Windows.Rect[] wrappers,
            System.Windows.Rect[] automation, System.Windows.Rect[] taskButtons, string result = "Completed",
            System.Windows.Rect[]? shellWrappers = null)
            => (IReadOnlyList<System.Windows.Rect>)merge.Invoke(null, [ordinary, wrappers, shellWrappers ?? empty,
                automation, taskButtons, Enum.Parse(status, result), empty, true])!;
        bool Classify(bool windows11, string hostName, string childName, bool verifiedParent, System.Windows.Rect rect)
            => (bool)isContainer.Invoke(null, [windows11, hostName, childName, verifiedParent, rect, host])!;
        var resolved = Occupied(native, containers, controls, buttons);
        var slot = (System.Windows.Rect?)findSlot.Invoke(null, [host.Width, host.Height, 1d, resolved]);
        var filled = new System.Windows.Rect(158, 4, 1762, 40);
        int failures = 0;
        var cases = new (string Name, bool Passed)[]
        {
            ("verified task buttons recover an actual slot and remain occupied",
                slot is not null && resolved.SequenceEqual(native.Concat(controls)) && resolved.All(r => !r.IntersectsWith(slot.Value))),
            ("genuinely filled taskbar remains without a slot",
                findSlot.Invoke(null, [host.Width, host.Height, 1d, Occupied(native, containers, [filled], [filled])]) is null),
            ("empty UIA fails closed", Occupied(native, containers, empty, empty).Contains(container)),
            ("unrelated UIA controls fail closed", Occupied(native, containers, [clock], empty).Contains(container)),
            ("task button outside the container fails closed", Occupied(native, containers, controls, [toolbar]).Contains(container)),
            ("timed out UIA retains native occupancy", Occupied(native, containers, controls, buttons, "TimedOut").SequenceEqual(native.Concat(containers))),
            ("failed UIA retains native occupancy", Occupied(native, containers, controls, buttons, "Failed").SequenceEqual(native.Concat(containers))),
            ("ambiguous duplicate containers stay blocked", Occupied(native, [container, container], controls, buttons).Count == 5),
            ("only the verified Windows 11 secondary task-list wrapper qualifies",
                Classify(true, "Shell_SecondaryTrayWnd", "MSTaskListWClass", true, container) &&
                !Classify(false, "Shell_SecondaryTrayWnd", "MSTaskListWClass", true, container) &&
                !Classify(true, "Shell_TrayWnd", "MSTaskListWClass", true, container) &&
                !Classify(true, "Shell_SecondaryTrayWnd", "OtherClass", true, container) &&
                !Classify(true, "Shell_SecondaryTrayWnd", "MSTaskListWClass", false, container) &&
                !Classify(true, "Shell_SecondaryTrayWnd", "MSTaskListWClass", true, realButton)),
            ("primary shell wrapper dropped only with completed UIA controls",
                Occupied(native, empty, controls, empty, shellWrappers: containers).SequenceEqual(native.Concat(controls))),
            ("primary shell wrapper stays on timed-out UIA",
                Occupied(native, empty, controls, empty, "TimedOut", containers).SequenceEqual(native.Concat(containers))),
            ("primary shell wrapper stays on failed UIA",
                Occupied(native, empty, controls, empty, "Failed", containers).SequenceEqual(native.Concat(containers))),
            ("primary shell wrapper stays without UIA controls",
                Occupied(native, empty, empty, empty, shellWrappers: containers).SequenceEqual(native.Concat(containers)))
        };
        foreach (var test in cases)
            if (!test.Passed) { Console.WriteLine($"FAIL: {test.Name}."); failures++; }
        if (failures == 0) Console.WriteLine($"PASS: {cases.Length} secondary task-list occupancy cases.");
        return failures;
    }

    private static int CheckAutoHideGeometry(Assembly product)
    {
        var layout = product.GetType("PrayerAutomation.UI.TaskbarPanelLayout", true)!;
        var safe = layout.GetMethod("IsBottomAutoHideTranslation", BindingFlags.NonPublic | BindingFlags.Static);
        if (safe is null) { Console.WriteLine("FAIL: no verified bottom auto-hide translation policy."); return 1; }
        var monitor = new System.Windows.Rect(1920, 0, 1920, 1080);
        var shown = new System.Windows.Rect(1920, 1032, 1920, 48);
        (string Name, System.Windows.Rect Current, bool Expected)[] cases =
        [
            ("fully shown", shown, true),
            ("partial slide", new(1920, 1052, 1920, 48), true),
            ("hidden strip", new(1920, 1078, 1920, 48), true),
            ("sideways change", new(1921, 1052, 1920, 48), false),
            ("resized", new(1920, 1052, 1920, 47), false),
            ("moved up", new(1920, 1031, 1920, 48), false),
            ("left the monitor", new(1920, 1080, 1920, 48), false)
        ];
        int failures = 0;
        foreach (var test in cases)
        {
            bool actual = (bool)safe.Invoke(null, [shown, test.Current, monitor])!;
            if (actual != test.Expected) { Console.WriteLine($"FAIL: {test.Name} -> {actual}."); failures++; }
        }
        if (failures == 0) Console.WriteLine($"PASS: {cases.Length} bottom auto-hide geometry cases.");
        return failures;
    }

    private static Task<T> StartCapture<T>()
    {
        _started = Clock.Elapsed;
        Interlocked.Increment(ref _captures);
        return new TaskCompletionSource<T>().Task;
    }

    private static void Pump(Dispatcher dispatcher, int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher)
        { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
