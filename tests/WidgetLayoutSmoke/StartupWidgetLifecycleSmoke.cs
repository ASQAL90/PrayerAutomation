extern alias ProductUi;

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Fixture = WidgetSettingsInteractionSmoke.Fixture;

/// <summary>Smoke test verifying widget startup lifecycle races with drafts, saves, discards, and shutdown.</summary>
internal static class StartupWidgetLifecycleSmoke
{
    /// <summary>Binding flags for instance members.</summary>
    private const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    /// <summary>Set once widget isolation metadata has been installed.</summary>
    private static bool _isolationInstalled;

    /// <summary>Installs metadata overrides isolating the widget window from activation, topmost, and hit testing.</summary>
    public static void InstallWidgetIsolation()
    {
        if (_isolationInstalled) return;
        Type widgetType = typeof(ProductUi::PrayerAutomation.UI.App).Assembly
            .GetType("PrayerAutomation.UI.ScheduleWidgetWindow", true)!;
        Window.ShowActivatedProperty.OverrideMetadata(widgetType,
            new FrameworkPropertyMetadata(false, null, (_, _) => false));
        Window.TopmostProperty.OverrideMetadata(widgetType,
            new FrameworkPropertyMetadata(false, null, (_, _) => false));
        UIElement.OpacityProperty.OverrideMetadata(widgetType,
            new UIPropertyMetadata(0d, null, (_, _) => 0d));
        UIElement.IsHitTestVisibleProperty.OverrideMetadata(widgetType,
            new UIPropertyMetadata(false, null, (_, _) => false));
        UIElement.IsEnabledProperty.OverrideMetadata(widgetType,
            new UIPropertyMetadata(false, null, (_, _) => false));
        _isolationInstalled = true;
    }

    /// <summary>Runs all startup-lifecycle cases against isolated fixtures.</summary>
    /// <param name="application">Application used to host the isolated fixtures.</param>
    public static void Run(Application application)
    {
        var failures = new List<string>();
        int cases = 0;
        foreach (bool tray in new[] { false, true })
        {
            Case("disabled-draft-" + (tray ? "tray" : "cancel"), true, false, (fixture, recovery) =>
            {
                string saved = Serialize(fixture);
                Assert(fixture.WidgetOrNull is null, "Startup race fixture must begin with no actual widget.");
                fixture.Field<CheckBox>("WidgetEnabledCheckBox").IsChecked = false;
                Pump();
                Assert(fixture.WidgetOrNull is null && Serialize(fixture) == saved,
                    "The actual Unchecked event must keep the disabled draft isolated while recovery is pending.");
                recovery.Complete();
                bool draftRespected = fixture.WidgetOrNull?.IsVisible != true;
                Discard(fixture, tray);
                bool baselineRestored = fixture.WidgetOrNull?.IsVisible == true &&
                    fixture.WidgetMode == "essential" && fixture.WidgetMotion == "static";
                Assert(Serialize(fixture) == saved, "Startup/Cancel/tray must not mutate saved scheduler inputs.");
                var errors = new List<string>();
                if (!draftRespected) errors.Add("Startup completion must respect an active disabled widget draft.");
                if (!baselineRestored) errors.Add(tray
                    ? "Tray hide after pending startup must restore the saved-enabled widget that was initially absent."
                    : "Cancel after pending startup must restore the saved-enabled widget that was initially absent.");
                Assert(errors.Count == 0, string.Join(Environment.NewLine, errors));
            });
            Case("motion-initial-null-" + (tray ? "tray" : "cancel"), true, false, (fixture, recovery) =>
            {
                string saved = Serialize(fixture);
                fixture.Select("WidgetMotionBox", "marquee");
                Window preview = fixture.Widget;
                Assert(preview.IsVisible && fixture.WidgetMotion == "marquee" &&
                    Find<TextBlock>(preview, "EssentialMarqueeText") is not null,
                    "The real WidgetMotionBox event must create an actual marquee preview from an initially absent widget.");
                recovery.Complete();
                Assert(ReferenceEquals(preview, fixture.WidgetOrNull) && fixture.WidgetMotion == "marquee",
                    "Startup completion must preserve the same actual window and its active motion draft.");
                Discard(fixture, tray);
                Assert(fixture.WidgetOrNull?.IsVisible == true && fixture.WidgetMotion == "static" &&
                    fixture.SelectedTag("WidgetMotionBox") == "static" && Serialize(fixture) == saved,
                    "Discard after startup must restore saved static motion and enabled visibility from an initial-null preview.");
            });
            Case("saved-disabled-preview-" + (tray ? "tray" : "cancel"), false, false, (fixture, recovery) =>
            {
                string saved = Serialize(fixture);
                fixture.Field<CheckBox>("WidgetEnabledCheckBox").IsChecked = true;
                fixture.Select("WidgetMotionBox", "marquee");
                Assert(fixture.Widget.IsVisible && fixture.WidgetMotion == "marquee",
                    "Checking the actual widget control must preview a saved-disabled widget without saving it.");
                recovery.Complete();
                Assert(fixture.Widget.IsVisible && fixture.WidgetMotion == "marquee",
                    "Startup must not suppress an enabled draft whose saved setting is disabled.");
                Discard(fixture, tray);
                Assert(fixture.WidgetOrNull is null && Serialize(fixture) == saved,
                    "Discard must close an initial-null temporary widget when the saved widget setting remains disabled.");
            });
            Case("discard-before-recovery-" + (tray ? "tray" : "cancel"), true, false, (fixture, recovery) =>
            {
                fixture.Select("WidgetMotionBox", "marquee");
                Discard(fixture, tray);
                Assert(fixture.WidgetOrNull is null,
                    "Discard before recovery completes must close the temporary initial-null preview.");
                recovery.Complete();
                Assert(fixture.Widget.IsVisible && fixture.WidgetMotion == "static",
                    "Startup after an earlier Cancel/tray hide must create the saved-enabled static widget.");
            });
        }
        Case("save-disabled-before-recovery", true, false, (fixture, recovery) =>
        {
            fixture.Field<CheckBox>("WidgetEnabledCheckBox").IsChecked = false;
            Save(fixture);
            Assert(fixture.SettingsType.GetProperty("WidgetEnabled", I)!.GetValue(fixture.Settings) is false,
                "The actual Save handler must establish the disabled draft as the saved baseline.");
            recovery.Complete();
            Assert(fixture.WidgetOrNull?.IsVisible != true,
                "Startup must not recreate a widget disabled by Save while recovery was pending.");
        });
        foreach (bool savedEnabled in new[] { false, true })
            Case("save-motion-manual-hide-before-recovery-" + savedEnabled, savedEnabled, false, (fixture, recovery) =>
            {
                fixture.Field<CheckBox>("WidgetEnabledCheckBox").IsChecked = true;
                fixture.Select("WidgetMotionBox", "marquee");
                Save(fixture);
                Window savedWidget = fixture.Widget;
                HideWidget(savedWidget);
                recovery.Complete();
                Assert(ReferenceEquals(savedWidget, fixture.WidgetOrNull) && !savedWidget.IsVisible &&
                    fixture.WidgetMotion == "marquee",
                    "Startup completion must preserve a newly saved widget's manual hidden state and saved motion.");
                Discard(fixture, false);
                Assert(!savedWidget.IsVisible && fixture.WidgetMotion == "marquee",
                    "Cancel after a completed Save must not roll back its saved motion or manual visibility.");
            });
        Case("preexisting-manual-hidden", true, true, (fixture, recovery) =>
        {
            Window widget = fixture.Widget;
            HideWidget(widget);
            recovery.Complete();
            Assert(ReferenceEquals(widget, fixture.WidgetOrNull) && !widget.IsVisible,
                "Startup completion must not unhide a preexisting manually hidden widget.");
        });
        Case("preexisting-hidden-motion-preview-cancel", true, true, (fixture, recovery) =>
        {
            Window widget = fixture.Widget;
            HideWidget(widget);
            fixture.Select("WidgetMotionBox", "marquee");
            Assert(widget.IsVisible && fixture.WidgetMotion == "marquee", "A deliberate motion preview must be visible.");
            recovery.Complete();
            Discard(fixture, false);
            Assert(ReferenceEquals(widget, fixture.WidgetOrNull) && !widget.IsVisible && fixture.WidgetMotion == "static",
                "Cancel must restore a preexisting widget's manually hidden state across pending startup.");
        });
        Case("shutdown-guard", true, false, (fixture, recovery) =>
        {
            fixture.SetAppField("_isShuttingDown", true);
            recovery.Complete();
            Assert(fixture.WidgetOrNull is null, "Startup completion must not create a widget during shutdown.");
        });
        foreach (bool savedEnabled in new[] { false, true })
            Case("normal-completion-" + savedEnabled, savedEnabled, false, (fixture, recovery) =>
            {
                recovery.Complete();
                Assert(savedEnabled ? fixture.WidgetOrNull?.IsVisible == true : fixture.WidgetOrNull is null,
                    "Normal isolated startup completion must follow the saved widget setting.");
            });
        Assert(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Console.WriteLine($"WIDGET_STARTUP_LIFECYCLE PASS: cases={cases} actual checkbox/motion/Cancel/Save/tray, initial-null, saved-disabled, manual-hidden, shutdown; production startup-completion call replay only.");

        /// <summary>Runs one fixture case, replaying suspended startup before verifying.</summary>
        /// <param name="name">Case name.</param>
        /// <param name="enabled">Whether the saved widget setting is enabled.</param>
        /// <param name="preexisting">Whether the fixture starts with a widget already present.</param>
        /// <param name="verify">Case body receiving the fixture and the startup-tail replay.</param>
        void Case(string name, bool enabled, bool preexisting, Action<Fixture, StartupTailReplay> verify)
        {
            cases++;
            try
            {
                using var fixture = new Fixture(application, isolateSave: true, initiallyHasWidget: preexisting,
                    savedWidgetEnabled: enabled, preventActivation: true);
                using var recovery = new StartupTailReplay(application, fixture);
                verify(fixture, recovery);
                Console.WriteLine("STARTUP_CASE PASS: " + name);
            }
            catch (InvalidOperationException exception)
            {
                if (exception.Message.StartsWith("Fail closed:", StringComparison.Ordinal)) throw;
                failures.Add(name + ": " + exception.Message);
                Console.WriteLine("STARTUP_CASE FAIL: " + name + " :: " + exception.Message);
            }
        }
    }

    /// <summary>Serializes the fixture settings for comparison.</summary>
    /// <param name="fixture">Isolated fixture.</param>
    /// <returns>The serialized settings JSON.</returns>
    private static string Serialize(Fixture fixture) => JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
    /// <summary>Clicks the real Save button and verifies the synthetic persistence readback.</summary>
    /// <param name="fixture">Isolated fixture.</param>
    private static void Save(Fixture fixture)
    {
        fixture.Field<Button>("SaveSettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(fixture.Field<TextBlock>("SettingsStatusLabel").Text.StartsWith("Pengaturan tersimpan.", StringComparison.Ordinal) &&
            fixture.StartupWrites == 1 && !fixture.StartupValue && fixture.Field<TabControl>("MainTabs").SelectedIndex == 3,
            "The real Save click must finish using synthetic persistence/startup boundaries and retain Settings tab.");
        using JsonDocument saved = JsonDocument.Parse(System.IO.File.ReadAllText(fixture.SavePath!));
        foreach (string name in new[] { "enabled", "auto_lock_enabled", "lock_enabled", "lock_screen_opt_in", "startup" })
            Assert(!saved.RootElement.GetProperty(name).GetBoolean(), "Synthetic Save readback must keep all consequential flags disabled.");
        Assert(saved.RootElement.GetProperty("widget").GetBoolean() ==
            (bool)fixture.SettingsType.GetProperty("WidgetEnabled", I)!.GetValue(fixture.Settings)! &&
            saved.RootElement.GetProperty("widget_motion").GetString() == fixture.SelectedTag("WidgetMotionBox"),
            "The isolated persistence file must read back the actual widget draft saved by the production handler.");
    }
    /// <summary>Discards changes via the cancel button or the tray close path.</summary>
    /// <param name="fixture">Isolated fixture.</param>
    /// <param name="tray">When true, closes via the window close (tray) path; otherwise clicks Batalkan perubahan.</param>
    private static void Discard(Fixture fixture, bool tray)
    {
        if (tray) fixture.MainWindow.Close();
        else Descendants(fixture.MainWindow).OfType<Button>().Single(button =>
            button.Content as string == "Batalkan perubahan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        if (tray) Assert(!fixture.MainWindow.IsVisible, "The actual Closing event must hide the main window to the tray.");
    }
    /// <summary>Clicks the widget's real hide button and verifies the window is hidden.</summary>
    /// <param name="widget">Widget window to hide.</param>
    private static void HideWidget(Window widget)
    {
        Descendants(widget).OfType<Button>().Single(button => button.Content as string == "×")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(!widget.IsVisible, "The actual widget hide button must hide the real window.");
    }
    /// <summary>Finds a descendant element by its automation ID, or null when absent.</summary>
    /// <typeparam name="T">Element type to match.</typeparam>
    /// <param name="root">Root to search.</param>
    /// <param name="id">Automation ID to match.</param>
    /// <returns>The matching element, or null.</returns>
    private static T? Find<T>(DependencyObject root, string id) where T : DependencyObject =>
        Descendants(root).OfType<T>().SingleOrDefault(element =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(element) == id);
    /// <summary>Enumerates a visual node's descendants depth-first, excluding the node itself.</summary>
    /// <param name="root">Root to enumerate from.</param>
    /// <returns>All descendants of the node.</returns>
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }
    /// <summary>Pumps the dispatcher at ContextIdle priority.</summary>
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
    /// <summary>Throws <see cref="InvalidOperationException"/> when the condition does not hold.</summary>
    /// <param name="condition">Condition that must be true.</param>
    /// <param name="message">Failure message used when the condition is false.</param>
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // Never invoke OnStartup: its prefix would create real mutex, tray, schedulers, and windows.
    /// <summary>Replays only production CompleteWidgetStartup, the synchronous startup tail called by OnStartup after its awaits.</summary>
    private sealed class StartupTailReplay : IDisposable
    {
        /// <summary>Application that owns the widget fields used by the startup tail.</summary>
        private readonly Application _application;
        /// <summary>Isolated fixture under test.</summary>
        private readonly Fixture _fixture;
        /// <summary>Production widget startup completion called directly after its IL placement is verified.</summary>
        private readonly MethodInfo _completeWidgetStartup;
        /// <summary>Set once the replayed tail finished.</summary>
        private bool _finished;
        /// <summary>Error captured from the replayed tail, if any.</summary>
        private Exception? _error;

        /// <summary>Creates the replay guard; does not complete until <see cref="Complete"/> is called.</summary>
        /// <param name="application">Application instance that owns the widget fields.</param>
        /// <param name="fixture">Isolated fixture holding the window under test.</param>
        public StartupTailReplay(Application application, Fixture fixture)
        {
            _application = application;
            _fixture = fixture;
            Assert(ReferenceEquals(SynchronizationContext.Current?.GetType(), typeof(DispatcherSynchronizationContext)),
                "Startup replay must be created on the installed WPF DispatcherSynchronizationContext.");
            Type appType = typeof(ProductUi::PrayerAutomation.UI.App);
            MethodInfo startup = appType.GetMethod("OnStartup", I)!;
            Type? machineType = startup.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
            Assert(machineType is not null, "Fail closed: production OnStartup must remain an async state machine.");
            _completeWidgetStartup = appType.GetMethod("CompleteWidgetStartup", I)
                ?? throw new InvalidOperationException("Fail closed: production CompleteWidgetStartup is missing.");
            Instruction[] il = Decode(machineType.GetMethod("MoveNext", I)!).ToArray();
            int completeCall = Array.FindIndex(il, instruction => instruction.OpCode == OpCodes.Call && Equals(instruction.Operand, _completeWidgetStartup));
            Assert(completeCall > 0,
                "Fail closed: production OnStartup must call CompleteWidgetStartup in its state machine.");
            int lastAwaitResult = -1;
            for (int index = 0; index < completeCall; index++)
            {
                if (il[index].OpCode.FlowControl == FlowControl.Call && il[index].Operand is MethodInfo call &&
                    call.Name == "GetResult" && call.DeclaringType?.Namespace == "System.Runtime.CompilerServices" &&
                    call.DeclaringType.Name.StartsWith("TaskAwaiter", StringComparison.Ordinal))
                    lastAwaitResult = index;
            }
            Assert(lastAwaitResult >= 0 && lastAwaitResult < completeCall,
                "Fail closed: production CompleteWidgetStartup must run after the last awaited startup operation.");
            VerifyNoStartupObjects();
            Console.WriteLine($"STARTUP_REPLAY_GUARD PASS: production=OnStartup complete-call-offset={il[completeCall].Offset} awaits-completed-before={lastAwaitResult < completeCall} prefix-calls=0 startup-objects=null.");
        }
        /// <summary>Invokes the verified production startup tail once.</summary>
        public void Complete()
        {
            Assert(!_finished, "Startup recovery must be completed only once.");
            try
            {
                Assert(Dispatcher.CurrentDispatcher.CheckAccess() &&
                    SynchronizationContext.Current is DispatcherSynchronizationContext,
                    "Production startup continuation must run on the fixture's UI dispatcher.");
                _completeWidgetStartup.Invoke(_application, null);
                Assert(Dispatcher.CurrentDispatcher.CheckAccess(),
                    "Production widget startup completion must remain on the UI dispatcher.");
                VerifyNoStartupObjects();
            }
            catch (Exception exception) { _error = exception; }
            finally { _finished = true; }
            Assert(_error is null, "Controlled production startup continuation failed: " + _error);
        }
        /// <summary>Completes the replay when it has not finished yet.</summary>
        public void Dispose() { if (!_finished) Complete(); }
        /// <summary>Fails closed when any startup object was created on the application.</summary>
        private void VerifyNoStartupObjects()
        {
            foreach (string name in new[] { "_singleInstanceMutex", "_tray", "_reminders", "_autoLock", "_lockScreenScheduler" })
                Assert(_fixture.AppField(name) is null,
                    "Fail closed: isolated startup tail must never create or run real startup objects (" + name + ").");
        }
    }

    /// <summary>Decoded IL instruction (offset, opcode, operand).</summary>
    private sealed record Instruction(int Offset, OpCode OpCode, object? Operand);
    /// <summary>Decodes method body IL into instructions; fails closed on unsupported operand types.</summary>
    /// <param name="method">Method to decode.</param>
    /// <returns>The decoded instruction sequence.</returns>
    private static IEnumerable<Instruction> Decode(MethodInfo method)
    {
        byte[] bytes = method.GetMethodBody()!.GetILAsByteArray()!;
        Dictionary<short, OpCode> codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(OpCode)).Select(field => (OpCode)field.GetValue(null)!)
            .GroupBy(op => op.Value).ToDictionary(group => group.Key, group => group.First());
        int cursor = 0;
        while (cursor < bytes.Length)
        {
            int offset = cursor;
            short value = bytes[cursor++];
            if (value == 0xfe) value = unchecked((short)(0xfe00 | bytes[cursor++]));
            OpCode op = codes[value];
            object? operand = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineI: operand = (sbyte)bytes[cursor++]; break;
                case OperandType.ShortInlineVar: operand = bytes[cursor++]; break;
                case OperandType.InlineVar: operand = BitConverter.ToUInt16(bytes, cursor); cursor += 2; break;
                case OperandType.InlineI: operand = ReadInt(); break;
                case OperandType.InlineI8: operand = BitConverter.ToInt64(bytes, cursor); cursor += 8; break;
                case OperandType.ShortInlineR: operand = BitConverter.ToSingle(bytes, cursor); cursor += 4; break;
                case OperandType.InlineR: operand = BitConverter.ToDouble(bytes, cursor); cursor += 8; break;
                case OperandType.ShortInlineBrTarget: int delta = (sbyte)bytes[cursor++]; operand = cursor + delta; break;
                case OperandType.InlineBrTarget: int distance = ReadInt(); operand = cursor + distance; break;
                case OperandType.InlineSwitch:
                    int count = ReadInt();
                    int end = cursor + count * 4;
                    var targets = new int[count];
                    for (int i = 0; i < count; i++) targets[i] = ReadInt() + end;
                    operand = targets;
                    break;
                case OperandType.InlineField: operand = method.Module.ResolveField(ReadInt()); break;
                case OperandType.InlineMethod: operand = method.Module.ResolveMethod(ReadInt()); break;
                case OperandType.InlineType: operand = method.Module.ResolveType(ReadInt()); break;
                case OperandType.InlineTok: operand = method.Module.ResolveMember(ReadInt()); break;
                case OperandType.InlineString:
                case OperandType.InlineSig: operand = ReadInt(); break;
                default: throw new InvalidOperationException("Fail closed: unsupported compiled startup IL operand.");
            }
            yield return new Instruction(offset, op, operand);
        }
        /// <summary>Reads a little-endian 32-bit integer at the cursor and advances it.</summary>
        /// <returns>The decoded integer.</returns>
        int ReadInt() { int value = BitConverter.ToInt32(bytes, cursor); cursor += 4; return value; }
    }
}

// WPF queues startup at Send priority in its constructor even without Run.
// Abort only that exact callback before any Dispatcher pump; retain the actual
// product App type so its compiled BAML resources still load without imitation.
/// <summary>Isolated WPF application factory suppressing the implicit constructor startup callback.</summary>
internal static class WpfApplicationIsolation
{
    /// <summary>Aborted implicit startup operation, if any.</summary>
    private static DispatcherOperation? _startup;
    /// <summary>Number of aborted implicit startup callbacks.</summary>
    private static int _abortedCallbacks;

    /// <summary>Creates the product application with its implicit startup callback aborted exactly once.</summary>
    /// <returns>The created application, with startup suppressed.</returns>
    internal static Application Create()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo callbackField = typeof(DispatcherOperation).GetField("_method", flags)
            ?? throw new InvalidOperationException("Fail closed: cannot verify the WPF constructor's queued startup callback.");
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.Hooks.OperationPosted += AbortStartup;
        try
        {
            var application = (Application)Activator.CreateInstance(typeof(ProductUi::PrayerAutomation.UI.App))!;
            Verify(application);
            return application;
        }
        finally { dispatcher.Hooks.OperationPosted -= AbortStartup; }

        /// <summary>Aborts the implicit WPF startup callback while pending; throws on any unexpected shape.</summary>
        /// <param name="sender">Event sender (unused).</param>
        /// <param name="e">Dispatcher hook event carrying the posted operation.</param>
        void AbortStartup(object? sender, DispatcherHookEventArgs e)
        {
            if (callbackField.GetValue(e.Operation) is not Delegate callback ||
                callback.Method.DeclaringType != typeof(Application) || callback.Method.Name != "<.ctor>b__1_0") return;
            if (e.Operation.Priority != DispatcherPriority.Send || e.Operation.Status != DispatcherOperationStatus.Pending ||
                !e.Operation.Abort())
                throw new InvalidOperationException("Fail closed: WPF startup callback must be aborted while still pending.");
            _startup = e.Operation;
            _abortedCallbacks++;
        }
    }

    /// <summary>Fails closed unless exactly one implicit startup callback was aborted and no startup objects exist.</summary>
    /// <param name="application">Application to verify.</param>
    internal static void Verify(Application application)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        if (_abortedCallbacks != 1 || _startup?.Status != DispatcherOperationStatus.Aborted)
            throw new InvalidOperationException("Fail closed: WPF's implicit startup callback must be suppressed exactly once.");
        foreach (string name in new[] { "_singleInstanceMutex", "_tray", "_reminders", "_autoLock", "_lockScreenScheduler" })
            if (typeof(ProductUi::PrayerAutomation.UI.App).GetField(name, flags)!.GetValue(application) is not null)
                throw new InvalidOperationException("Fail closed: the harness must not enter production startup (" + name + ").");
        Console.WriteLine("WPF_STARTUP_SUPPRESSED PASS: implicit-callbacks-aborted=1 production-prefix=0 app.Run=0 scheduler-objects=0.");
    }
}
