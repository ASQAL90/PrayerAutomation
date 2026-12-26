extern alias ProductUi;

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>
/// WPF smoke test proving the guided lock-screen repair window renders every dynamic
/// label in the active language immediately, without a source-language frame when
/// the user switches between Picture, Slideshow, and Spotlight.
/// </summary>
internal static class Program
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<string> Failures = [];

    [STAThread]
    private static int Main()
    {
        Application? application = null;
        try
        {
            application = CreateApplicationWithoutStartup();
            application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            application.DispatcherUnhandledException += (_, e) =>
            {
                Failures.Add("Dispatcher: " + e.Exception.GetType().Name + ": " + e.Exception.Message);
                e.Handled = true;
            };
            typeof(ProductUi::PrayerAutomation.UI.App).GetMethod("InitializeComponent", Members)!
                .Invoke(application, null);
            Assembly ui = typeof(ProductUi::PrayerAutomation.UI.App).Assembly;
            Type themeType = ui.GetType("PrayerAutomation.UI.ThemeManager", true)!;
            themeType.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!
                .Invoke(null, [application, "light"]);
            RunRepairLanguageCase(ui);
            CheckArtworkLanguage(ui);
        }
        catch (Exception ex)
        {
            Failures.Add("Unhandled: " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);
        }
        finally
        {
            try { application?.Shutdown(); } catch (Exception) { }
        }

        if (Failures.Count == 0)
        {
            Console.WriteLine("PASS: guided repair window keeps English dynamic text without an Indonesian frame while switching categories.");
            return 0;
        }
        foreach (string failure in Failures.Distinct()) Console.WriteLine("FAIL: " + failure);
        return 1;
    }

    private static Application CreateApplicationWithoutStartup()
    {
        FieldInfo callbackField = typeof(DispatcherOperation).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Fail closed: WPF startup-callback inspection is unavailable.");
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        DispatcherOperation? startup = null;
        int aborted = 0;
        dispatcher.Hooks.OperationPosted += AbortStartup;
        Application application;
        try
        {
            application = (Application)Activator.CreateInstance(typeof(ProductUi::PrayerAutomation.UI.App))!;
        }
        finally
        {
            dispatcher.Hooks.OperationPosted -= AbortStartup;
        }
        if (aborted != 1 || startup?.Status != DispatcherOperationStatus.Aborted)
            throw new InvalidOperationException("Fail closed: implicit WPF startup must be suppressed exactly once before pumping.");
        return application;

        void AbortStartup(object? sender, DispatcherHookEventArgs e)
        {
            if (callbackField.GetValue(e.Operation) is not Delegate callback ||
                callback.Method.DeclaringType != typeof(Application) || callback.Method.Name != "<.ctor>b__1_0") return;
            if (e.Operation.Priority != DispatcherPriority.Send || e.Operation.Status != DispatcherOperationStatus.Pending ||
                !e.Operation.Abort())
                throw new InvalidOperationException("Fail closed: WPF startup callback must be aborted while still pending.");
            startup = e.Operation;
            aborted++;
        }
    }

    private static void RunRepairLanguageCase(Assembly ui)
    {
        Type localizationType = ui.GetType("PrayerAutomation.UI.LocalizationService", true)!;
        Type localizationUiType = ui.GetType("PrayerAutomation.UI.LocalizationUi", true)!;
        localizationType.GetMethod("Initialize", Statics)!.Invoke(null, ["en", null]);
        localizationUiType.GetMethod("Initialize", Statics)!.Invoke(null, null);
        Type repairType = ui.GetType("PrayerAutomation.UI.LockScreenModeRepairWindow", true)!;
        ConstructorInfo constructor = repairType.GetConstructor(Members, null, [typeof(Func<bool>)], null)
            ?? throw new InvalidOperationException("The repair-window constructor is missing.");
        Window window = (Window)constructor.Invoke([(Func<bool>)(() => false)]);
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -3000;
        window.Top = -3000;
        window.Opacity = 0;
        string[] indonesianMarkers =
        [
            "Panduan:", "Langkah berikutnya", "Tahap 1", "Tahap 2", "Pastikan mode", "Pasang ulang foto",
            "Muat ulang LockApp", "Cadangkan & reset", "Selesaikan reset", "Butuh mode", "Menunggu mode",
            "pemulihan", "kebijakan", "Transaksi", "Gambar layar", "Pilih foto", "Diperbarui", "otomatis tiap",
            "Selesai", "Bukan mode", "Kategori dipilih", "Status diperiksa", "Kategori perbaikan"
        ];
        try
        {
            window.Show();
            StackPanel stepList = (StackPanel)window.FindName("StepList")!;
            FieldInfo statusField = repairType.GetField("_status", Members)!;
            for (int attempt = 0; attempt < 120; attempt++)
            {
                if (statusField.GetValue(window) is not null && stepList.Children.Count > 0) break;
                Thread.Sleep(50);
                Pump();
            }
            Check(statusField.GetValue(window) is not null && stepList.Children.Count > 0,
                "The repair window must finish inspecting status and render steps for the language check.");
            window.UpdateLayout();
            Pump();

            FrameworkElement[] dynamicRoots =
            [
                (FrameworkElement)window.FindName("GuideTitleText")!,
                (FrameworkElement)window.FindName("GuideStageText")!,
                (FrameworkElement)window.FindName("ModeNameText")!,
                (FrameworkElement)window.FindName("WarnText")!,
                (FrameworkElement)window.FindName("StatusList")!,
                stepList,
                (FrameworkElement)window.FindName("LogList")!
            ];
            string? FindIndonesian()
            {
                foreach (FrameworkElement root in dynamicRoots)
                {
                    foreach (TextBlock text in Descendants(root).OfType<TextBlock>())
                    {
                        if (string.IsNullOrWhiteSpace(text.Text)) continue;
                        foreach (string marker in indonesianMarkers)
                            if (text.Text.Contains(marker, StringComparison.Ordinal)) return text.Text;
                    }
                }
                return null;
            }

            string? initial = FindIndonesian();
            Check(initial is null,
                "Dynamic repair-window text must already be English after loading: " + initial);
            foreach (string buttonName in new[] { "SlideshowCategoryButton", "SpotlightCategoryButton", "PictureCategoryButton" })
            {
                Button category = (Button)window.FindName(buttonName)!;
                category.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                string? immediate = FindIndonesian();
                Check(immediate is null,
                    $"Switching category through {buttonName} must not expose an Indonesian text frame: " + immediate);
                Pump();
                string? settled = FindIndonesian();
                Check(settled is null,
                    "Dynamic repair-window text must remain English after switching category: " + settled);
            }
            TextBlock guideTitle = (TextBlock)window.FindName("GuideTitleText")!;
            Check(guideTitle.Text.StartsWith("Guide:", StringComparison.Ordinal),
                "The guide title must be English after switching categories, got: " + guideTitle.Text);
        }
        finally
        {
            window.Close();
            Pump();
            localizationType.GetMethod("SetLanguage", Statics)!.Invoke(null, ["id"]);
        }
    }

    private static void CheckArtworkLanguage(Assembly ui)
    {
        Type localizationType = ui.GetType("PrayerAutomation.UI.LocalizationService", true)!;
        MethodInfo translate = localizationType.GetMethod("T", Statics)!;
        MethodInfo setLanguage = localizationType.GetMethod("SetLanguage", Statics)!;
        Type rendererType = ui.GetType("PrayerAutomation.UI.LockScreenImageRenderer", true)!;
        MethodInfo renderPreview = rendererType.GetMethod("RenderPreview", Statics)!;
        byte[] Render(string language, string triggerKey)
        {
            setLanguage.Invoke(null, [language]);
            BitmapSource image = (BitmapSource)renderPreview.Invoke(null, [triggerKey, TimeSpan.FromHours(12)])!;
            Check(image.PixelWidth == 1280 && image.PixelHeight == 720,
                "Lock-screen preview must render at 1280x720.");
            BitmapSource converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int stride = converted.PixelWidth * 4;
            byte[] pixels = new byte[stride * converted.PixelHeight];
            converted.CopyPixels(pixels, stride, 0);
            return pixels;
        }
        int CountTitlePixels(byte[] pixels)
        {
            // Title band around baseline y=430 (scaled to 720p); gold title glyphs are warm and bright.
            int count = 0;
            for (int y = 230; y < 300; y++)
            for (int x = 240; x < 1040; x++)
            {
                int index = (y * 1280 + x) * 4;
                int b = pixels[index], g = pixels[index + 1], r = pixels[index + 2];
                if (r > 180 && g > 140 && b < 190 && r - b > 30) count++;
            }
            return count;
        }
        setLanguage.Invoke(null, ["id"]);
        Check((string)translate.Invoke(null, ["Sedang sholat"])! == "Sedang sholat" &&
              (string)translate.Invoke(null, ["Mohon tidak mengganggu"])! == "Mohon tidak mengganggu",
            "Indonesian lock-screen artwork strings must keep the approved copy.");
        byte[] indonesian = Render("id", "Dhuhr");
        int indonesianTitle = CountTitlePixels(indonesian);
        setLanguage.Invoke(null, ["en"]);
        Check((string)translate.Invoke(null, ["Sedang sholat"])! == "Currently praying" &&
              (string)translate.Invoke(null, ["Mohon tidak mengganggu"])! == "Please do not disturb",
            "English lock-screen artwork strings must translate title and notice.");
        byte[] english = Render("en", "Dhuhr");
        int englishTitle = CountTitlePixels(english);
        Check(indonesianTitle > 500 && englishTitle > 500,
            $"Both localized previews must draw the gold title: id={indonesianTitle}, en={englishTitle}.");
        Check(!indonesian.SequenceEqual(english),
            "Indonesian and English lock-screen previews must render different localized text.");
        setLanguage.Invoke(null, ["id"]);
    }

    private static void Check(bool condition, string failure)
    {
        if (!condition) Failures.Add(failure);
    }

    private static void Pump() =>
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (DependencyObject child in Descendants(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }
}
