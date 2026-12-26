// Applies theme palettes to the WPF application resource dictionary.
using System.Windows;
using System.Windows.Media;

namespace PrayerAutomation.UI;

/// <summary>Applies the selected theme by updating application-level brush and radius resources.</summary>
internal static class ThemeManager
{
    /// <summary>The palette currently applied to the application resources.</summary>
    internal static ThemePalette Current { get; private set; } = ThemeCatalog.Get("light");

    /// <summary>Applies the theme identified by themeId to the application's resource dictionary.</summary>
    /// <param name="application">The WPF application whose resources are updated.</param>
    /// <param name="themeId">Theme id to apply; unknown values fall back to the default theme.</param>
    public static void Apply(System.Windows.Application application, string? themeId)
    {
        ArgumentNullException.ThrowIfNull(application);
        Current = ThemeCatalog.Get(themeId);
        ResourceDictionary resources = application.Resources;
        resources["AppBackgroundBrush"] = ToBrush(Current.Canvas);
        resources["SurfaceBrush"] = ToBrush(Current.Surface);
        resources["SurfaceAltBrush"] = ToBrush(Current.SurfaceAlt);
        resources["InputBackgroundBrush"] = Current.Id is "classic" or "xp" ? Brushes.White : ToBrush(Current.Surface);
        resources["PrimaryTextBrush"] = ToBrush(Current.PrimaryText);
        resources["MutedTextBrush"] = ToBrush(Current.MutedText);
        resources["AppBorderBrush"] = ToBrush(Current.Border);
        resources["AccentBrush"] = ToBrush(Current.Accent);
        resources["AccentTextBrush"] = ToBrush(Current.AccentText);
        resources["ErrorTextBrush"] = ToBrush(Current.ErrorText);
        resources["SuccessTextBrush"] = ToBrush(Current.SuccessText);
        resources["WarningTextBrush"] = ToBrush(Current.WarningText);
        resources["NoteTextBrush"] = ToBrush(Current.NoteText);
        resources["CalloutBackgroundBrush"] = ToBrush(ThemeCatalog.CalloutBackground(Current));
        resources["CardCornerRadius"] = new CornerRadius(Current.CornerRadius);
        ApplyChrome(resources, Current);
        AppBranding.Apply(resources, Current);
        ThemeWindowChrome.RefreshAll(application);
    }

    /// <summary>Applies per-theme button, tab, card-header, titlebar, and window-chrome tokens.</summary>
    /// <param name="resources">Application resources to populate.</param>
    /// <param name="p">Active theme palette.</param>
    private static void ApplyChrome(ResourceDictionary resources, ThemePalette p)
    {
        bool classic = p.Id == "classic";
        bool xp = p.Id == "xp";
        bool mac = p.Id == "macos";
        bool adwaita = p.Id == "adwaita";
        bool flat = !classic && !xp && !mac && !adwaita;

        double corner = classic ? 0 : xp ? 3 : mac || adwaita ? 6 : p.Id == "light" ? 3 : 4;
        resources["ControlCornerRadius"] = new CornerRadius(corner);
        // OS-shaped outer window frames: XP Luna rounds the top corners only,
        // macOS/Adwaita round all four, while Classic and flat app themes stay square.
        resources["WindowCornerRadius"] = p.Id switch
        {
            "xp" => new CornerRadius(8, 8, 0, 0),
            "macos" => new CornerRadius(10),
            "adwaita" => new CornerRadius(15),
            _ => new CornerRadius(0)
        };
        resources["ControlFontFamily"] = new FontFamily(xp || classic ? "Tahoma" : "Segoe UI");

        Brush surface = ToBrush(p.Surface);
        Brush surfaceAlt = ToBrush(p.SurfaceAlt);
        Brush accent = ToBrush(p.Accent);
        Brush accentText = ToBrush(p.AccentText);
        Brush appBorder = ToBrush(p.Border);
        Brush primaryText = ToBrush(p.PrimaryText);
        Brush mutedText = ToBrush(p.MutedText);

        // Standard button chrome.
        resources["ButtonBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFFFF", 0), ("#F4F3EE", 0.45), ("#E3E0D6", 0.85), ("#D6D0C5", 1))
            : mac ? Gradient(("#FFFFFF", 0), ("#F4F4F6", 0.55), ("#ECECEF", 1))
            : adwaita ? ToBrush("#E6E6E7")
            : surface;
        resources["ButtonHoverBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFFFF", 0), ("#FFFAEA", 0.5), ("#FFF2CC", 1))
            : mac ? Gradient(("#FFFFFF", 0), ("#F7F7F9", 0.5), ("#F0F0F3", 1))
            : adwaita ? ToBrush("#DDDDDE") : surfaceAlt;
        resources["ButtonPressedBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#E6E3D9", 0), ("#D5D1C6", 1))
            : mac ? ToBrush("#E1E1E5") : adwaita ? ToBrush("#BFBFC1") : accent;
        resources["ButtonDisabledBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? ToBrush("#F5F4EA") : mac ? ToBrush("#F5F5F7") : adwaita ? ToBrush("#F2F1F3") : surfaceAlt;
        resources["ButtonBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#003C74")
            : mac ? ToBrush("#C6C6CC") : adwaita ? ToBrush("#CDC7C2") : appBorder;
        resources["ButtonHoverBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#E68B2C")
            : mac ? ToBrush("#B4B4BC") : adwaita ? ToBrush("#C8C8CB") : appBorder;
        resources["ButtonPressedBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#003C74")
            : mac ? ToBrush("#A6A6AE") : adwaita ? ToBrush("#B8B8BC") : flat ? accent : appBorder;
        Brush buttonForeground = classic ? ToBrush("#111111") : xp ? ToBrush("#000000") : primaryText;
        resources["ButtonForegroundBrush"] = buttonForeground;
        resources["ButtonHoverForegroundBrush"] = buttonForeground;
        resources["ButtonPressedForegroundBrush"] = flat ? accentText : buttonForeground;
        resources["ButtonDisabledForegroundBrush"] = mutedText;
        resources["ButtonBevelBrush"] = classic ? ToBrush("#FFFFFF") : xp ? ToBrush("#B3FFFFFF")
            : mac ? ToBrush("#CCFFFFFF") : Brushes.Transparent;
        resources["ButtonBevelThickness"] = classic || xp || mac ? new Thickness(1, 1, 0, 0) : new Thickness(0);
        resources["ButtonBevelDarkBrush"] = classic ? ToBrush("#000000") : Brushes.Transparent;
        resources["ButtonBevelDarkThickness"] = classic ? new Thickness(0, 0, 1, 1) : new Thickness(0);
        resources["ButtonBevelMargin"] = classic ? new Thickness(0) : new Thickness(1);
        resources["ButtonBevelInnerMargin"] = classic ? new Thickness(1) : new Thickness(0);
        resources["ButtonBevelInnerLightBrush"] = classic ? ToBrush("#DFDFDF") : Brushes.Transparent;
        resources["ButtonBevelInnerLightThickness"] = classic ? new Thickness(1, 1, 0, 0) : new Thickness(0);
        resources["ButtonBevelInnerDarkBrush"] = classic ? ToBrush("#808080") : Brushes.Transparent;
        resources["ButtonBevelInnerDarkThickness"] = classic ? new Thickness(0, 0, 1, 1) : new Thickness(0);
        resources["ButtonPressedBevelDarkBrush"] = classic ? ToBrush("#000000") : Brushes.Transparent;
        resources["ButtonPressedBevelDarkThickness"] = classic ? new Thickness(1, 1, 0, 0) : new Thickness(0);
        resources["ButtonPressedBevelLightBrush"] = classic ? ToBrush("#FFFFFF") : Brushes.Transparent;
        resources["ButtonPressedBevelLightThickness"] = classic ? new Thickness(0, 0, 1, 1) : new Thickness(0);

        // Primary/default action button chrome.
        resources["PrimaryButtonBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFFFF", 0), ("#F4F3EE", 0.45), ("#E3E0D6", 0.85), ("#D6D0C5", 1))
            : mac ? Gradient(("#1577DF", 0), ("#0069D9", 0.5), ("#0060C6", 1))
            : adwaita ? ToBrush("#1C71D8")
            : accent;
        resources["PrimaryButtonHoverBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFFFF", 0), ("#FFFAEA", 0.5), ("#FFF2CC", 1))
            : mac ? Gradient(("#0E72DD", 0), ("#0063CE", 0.5), ("#005AB9", 1))
            : adwaita ? ToBrush("#1A66C4")
            : accent;
        resources["PrimaryButtonPressedBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#E6E3D9", 0), ("#D5D1C6", 1))
            : mac ? ToBrush("#0051A8") : adwaita ? ToBrush("#1659AE") : accent;
        resources["PrimaryButtonForegroundBrush"] = classic || xp ? ToBrush("#000000")
            : mac || adwaita ? Brushes.White : accentText;
        resources["PrimaryButtonHoverForegroundBrush"] = resources["PrimaryButtonForegroundBrush"];
        resources["PrimaryButtonPressedForegroundBrush"] = resources["PrimaryButtonForegroundBrush"];
        resources["PrimaryButtonBorderBrush"] = classic ? Brushes.Transparent
            : xp ? ToBrush("#003C74") : mac ? ToBrush("#0058B0") : adwaita ? ToBrush("#1659AE") : accent;
        resources["PrimaryButtonBorderThickness"] = classic || xp ? new Thickness(1) : new Thickness(1);

        // Destructive action button chrome.
        resources["DangerButtonBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FDF3EA", 0), ("#F8D9BC", 1))
            : mac ? Brushes.White : adwaita ? ToBrush("#F7DEDF") : surface;
        resources["DangerButtonHoverBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FCE6D2", 0), ("#F3C79F", 1))
            : mac ? ToBrush("#FDECEA") : adwaita ? ToBrush("#F1CED0") : p.Id == "light" ? ToBrush("#FDECEC") : p.Id == "dark" ? ToBrush("#3A1F22") : p.Id == "nord" ? ToBrush("#4A3B45") : ToBrush("#3B2733");
        resources["DangerButtonPressedBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#F2C79F", 0), ("#E6B07E", 1))
            : mac ? ToBrush("#FADBD8") : adwaita ? ToBrush("#E8B8BC") : p.Id == "light" ? ToBrush("#FAD4D4") : p.Id == "dark" ? ToBrush("#5A2B31") : p.Id == "nord" ? ToBrush("#5A3E47") : ToBrush("#4A2C3D");
        resources["DangerButtonForegroundBrush"] = classic ? ToBrush("#800000")
            : xp ? ToBrush("#7A2E00") : mac ? ToBrush("#C0392B") : adwaita ? ToBrush("#A51D2D") : ToBrush(p.ErrorText);
        resources["DangerButtonHoverForegroundBrush"] = resources["DangerButtonForegroundBrush"];
        resources["DangerButtonPressedForegroundBrush"] = adwaita ? ToBrush("#8A1A25") : resources["DangerButtonForegroundBrush"];
        resources["DangerButtonBorderBrush"] = classic ? Brushes.Transparent
            : xp ? ToBrush("#B35C00") : mac ? ToBrush("#E5B4AE") : adwaita ? ToBrush("#E3B9BC") : flat ? ToBrush(p.ErrorText) : ToBrush(p.ErrorText);

        // Tab chrome.
        resources["TabCornerRadius"] = classic ? new CornerRadius(0)
            : new CornerRadius(corner, corner, 0, 0);
        resources["TabBackgroundBrush"] = classic ? ToBrush(p.Canvas)
            : xp ? Gradient(("#FFFFFF", 0), ("#FAFAF9", 0.26), ("#F0F0EA", 0.95), ("#ECEBE5", 1))
            : mac || adwaita ? surfaceAlt : surface;
        resources["TabHoverBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFDF5", 0), ("#F1E7CF", 1))
            : mac ? ToBrush("#F5F5F7") : adwaita ? ToBrush("#F5F5F5") : surfaceAlt;
        resources["TabSelectedBackgroundBrush"] = classic ? ToBrush(p.Canvas)
            : xp || mac || adwaita ? Brushes.White : accent;
        resources["TabContentBackgroundBrush"] = classic ? ToBrush(p.Canvas)
            : xp || mac || adwaita ? Brushes.White : (Brush)resources["AppBackgroundBrush"];
        resources["TabBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#919B9C") : appBorder;
        resources["TabHoverBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#E68B2C")
            : adwaita ? ToBrush("#BFB8B1") : mac ? appBorder : accent;
        resources["TabSelectedBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#919B9C")
            : mac || adwaita ? appBorder : accent;
        resources["TabInactiveForegroundBrush"] = classic || xp ? ToBrush("#111111") : primaryText;
        resources["TabSelectedForegroundBrush"] = classic || xp ? ToBrush("#111111")
            : mac || adwaita ? primaryText : accentText;
        resources["TabSelectedAccentBrush"] = xp ? ToBrush("#E68B2C") : adwaita ? accent : Brushes.Transparent;
        resources["TabSelectedAccentHeight"] = xp ? 3d : adwaita ? 4d : 0d;
        resources["TabAccentVerticalAlignment"] = adwaita ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        resources["TabAccentMargin"] = adwaita ? new Thickness(1, 0, 1, 0) : new Thickness(1, 1, 1, 0);
        // Classic raised 3D bevel: outer highlight/shadow plus inner light/shadow, matching Win32 3D edge colors.
        resources["TabBevelOuterMargin"] = classic ? new Thickness(0) : new Thickness(0);
        resources["TabBevelInnerMargin"] = classic ? new Thickness(1) : new Thickness(0);
        resources["TabBevelLightBrush"] = classic ? ToBrush("#FFFFFF") : Brushes.Transparent;
        resources["TabBevelLightThickness"] = classic ? new Thickness(1, 1, 0, 0) : new Thickness(0);
        resources["TabBevelDarkBrush"] = classic ? ToBrush("#000000") : Brushes.Transparent;
        resources["TabBevelDarkThickness"] = classic ? new Thickness(0, 0, 1, 1) : new Thickness(0);
        resources["TabBevelInnerLightBrush"] = classic ? ToBrush("#DFDFDF") : Brushes.Transparent;
        resources["TabBevelInnerLightThickness"] = classic ? new Thickness(1, 1, 0, 0) : new Thickness(0);
        resources["TabBevelInnerDarkBrush"] = classic ? ToBrush("#808080") : Brushes.Transparent;
        resources["TabBevelInnerDarkThickness"] = classic ? new Thickness(0, 0, 1, 1) : new Thickness(0);
        resources["TabSelectedSeamHeight"] = classic ? 4d : xp || mac || adwaita ? 3d : 0d;
        resources["TabSelectedSeamBrush"] = classic ? ToBrush(p.Canvas)
            : xp || mac || adwaita ? Brushes.White : Brushes.Transparent;
        resources["TabSelectedSeamMargin"] = classic ? new Thickness(0, 0, 0, -1) : new Thickness(1, 0, 1, -1);
        resources["TabMinHeight"] = classic ? 26d : 28d;
        resources["TabSelectedMinHeight"] = 28d;
        resources["TabMargin"] = classic ? new Thickness(0, 2, 2, 0) : new Thickness(0, 0, 2, 0);
        resources["TabSelectedMargin"] = new Thickness(0, 0, 2, 0);

        // Card/group header chrome.
        resources["CardHeaderBackgroundBrush"] = classic ? ToBrush(p.Canvas)
            : xp ? Gradient(("#FFFFFF", 0), ("#F0F0EA", 1)) : Brushes.Transparent;
        resources["CardHeaderBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#003C74") : Brushes.Transparent;
        resources["CardHeaderBorderThickness"] = xp ? new Thickness(1) : new Thickness(0);
        resources["CardHeaderPadding"] = classic ? new Thickness(4, 0, 4, 0)
            : xp ? new Thickness(8, 2, 8, 2) : new Thickness(0);
        resources["CardHeaderCornerRadius"] = xp ? new CornerRadius(3) : new CornerRadius(0);
        resources["CardHeaderForegroundBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#00267F") : primaryText;

        // Titlebar and caption chrome.
        Brush titlebarBackground = p.Id switch
        {
            "classic" => HorizontalGradient(("#000080", 0), ("#1084D0", 1)),
            "xp" => Gradient(("#3D95FF", 0), ("#0054E3", 0.10), ("#0372FF", 0.84), ("#0144D0", 1)),
            "macos" => ToBrush("#F6F6F6"),
            "adwaita" => Brushes.White,
            "nord" => ToBrush("#2E3440"),
            "dracula" => ToBrush("#21222C"),
            "dark" => ToBrush(p.Canvas),
            _ => ToBrush(p.Canvas)
        };
        Brush titlebarForeground = classic || xp ? Brushes.White : primaryText;
        resources["TitleBarBackgroundBrush"] = titlebarBackground;
        resources["TitleBarForegroundBrush"] = titlebarForeground;
        resources["TitleBarFontWeight"] = classic || xp || adwaita ? FontWeights.Bold : FontWeights.SemiBold;
        resources["TitleBarBorderBrush"] = classic ? Brushes.Transparent
            : xp ? ToBrush("#003CAA") : mac ? ToBrush("#D3D3D8") : adwaita ? ToBrush("#E1E1E2")
            : flat ? appBorder : appBorder;
        resources["TitleBarBorderThickness"] = new Thickness(0, 0, 0, 1);
        resources["MacCloseVisibility"] = mac ? Visibility.Visible : Visibility.Collapsed;
        resources["StandardCloseVisibility"] = mac ? Visibility.Collapsed : Visibility.Visible;
        resources["CaptionButtonCornerRadius"] = classic ? new CornerRadius(0)
            : xp ? new CornerRadius(3) : mac || adwaita ? new CornerRadius(14) : new CornerRadius(p.Id is "light" or "dark" ? 5 : 4);
        resources["CaptionButtonBackgroundBrush"] = classic ? ToBrush("#C0C0C0") : Brushes.Transparent;
        resources["CaptionButtonForegroundBrush"] = classic ? ToBrush("#111111") : xp ? Brushes.White : primaryText;
        resources["LanguageFlagCornerRadius"] = classic ? new CornerRadius(0) : xp ? new CornerRadius(2) : new CornerRadius(11);
        resources["CaptionButtonBorderBrush"] = Brushes.Transparent;
        resources["CaptionButtonBorderThickness"] = classic ? new Thickness(1) : new Thickness(0);
        resources["CaptionButtonHoverBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? ToBrush("#40FFFFFF") : mac ? ToBrush("#E5E5EA") : adwaita ? ToBrush("#E8E7E5") : surfaceAlt;
        resources["CaptionButtonPressedBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? ToBrush("#25FFFFFF") : mac ? ToBrush("#D5D5DA") : adwaita ? ToBrush("#D6D5D3") : surface;
        resources["CaptionButtonHoverForegroundBrush"] = classic || xp ? Brushes.Black : primaryText;
        resources["CaptionButtonPressedForegroundBrush"] = classic || xp ? Brushes.Black : primaryText;
        if (xp) resources["CaptionButtonHoverForegroundBrush"] = Brushes.White;
        if (xp) resources["CaptionButtonPressedForegroundBrush"] = Brushes.White;
        resources["CaptionCloseBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#E66464", 0), ("#A80000", 1))
            : mac ? ToBrush("#FF5F57") : Brushes.Transparent;
        resources["CaptionCloseForegroundBrush"] = classic ? ToBrush("#111111")
            : xp || mac ? Brushes.White : titlebarForeground;
        resources["CaptionCloseBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#0A246A")
            : mac ? ToBrush("#E0463E") : Brushes.Transparent;
        resources["CaptionCloseBorderThickness"] = classic || xp ? new Thickness(1) : new Thickness(0);
        resources["CaptionCloseHoverBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#F07A7A", 0), ("#C00000", 1))
            : mac ? ToBrush("#FF3B30") : adwaita ? ToBrush("#E0DFDD") : p.Id == "light" ? ToBrush("#C42B1C")
            : p.Id == "dark" ? ToBrush("#C42B1C") : p.Id == "nord" ? ToBrush("#8F3A44") : ToBrush("#C53030");
        resources["CaptionClosePressedBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#B00000", 0), ("#780000", 1))
            : mac ? ToBrush("#D70015") : adwaita ? ToBrush("#CFCECC") : p.Id == "light" ? ToBrush("#9E2115")
            : p.Id == "dark" ? ToBrush("#9E2115") : p.Id == "nord" ? ToBrush("#6E2B33") : ToBrush("#8E1B1B");
        resources["CaptionCloseHoverForegroundBrush"] = classic || adwaita ? primaryText
            : classic ? Brushes.Black : flat ? Brushes.White : Brushes.White;
        if (classic) resources["CaptionCloseHoverForegroundBrush"] = Brushes.Black;
        if (adwaita) resources["CaptionCloseHoverForegroundBrush"] = primaryText;
        resources["CaptionClosePressedForegroundBrush"] = resources["CaptionCloseHoverForegroundBrush"];

        // Child-window header and close button tokens.
        resources["WindowHeaderBackgroundBrush"] = titlebarBackground;
        resources["WindowHeaderForegroundBrush"] = titlebarForeground;
        resources["WindowHeaderBorderBrush"] = resources["TitleBarBorderBrush"];
        resources["WindowHeaderBorderThickness"] = resources["TitleBarBorderThickness"];
        resources["WindowCloseBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#E66464", 0), ("#A80000", 1))
            : mac ? ToBrush("#FF5F57") : adwaita ? Brushes.Transparent : surface;
        resources["WindowCloseForegroundBrush"] = classic ? ToBrush("#111111")
            : xp || mac ? Brushes.White : adwaita ? primaryText : primaryText;
        resources["WindowCloseBorderBrush"] = classic ? Brushes.Transparent : xp ? ToBrush("#0A246A")
            : mac ? ToBrush("#E0463E") : adwaita ? Brushes.Transparent : appBorder;
        resources["WindowCloseBorderThickness"] = classic || xp ? new Thickness(1) : adwaita || mac ? new Thickness(0) : new Thickness(1);
        resources["WindowCloseHoverBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#F07A7A", 0), ("#C00000", 1))
            : mac ? ToBrush("#FF3B30") : adwaita ? surfaceAlt : p.Id is "nord" ? ToBrush("#8F3A44")
            : p.Id is "dracula" ? ToBrush("#C53030") : surfaceAlt;
        resources["WindowClosePressedBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#B00000", 0), ("#780000", 1))
            : mac ? ToBrush("#D70015") : adwaita ? ToBrush("#D6D5D3") : p.Id is "nord" ? ToBrush("#6E2B33")
            : p.Id is "dracula" ? ToBrush("#8E1B1B") : accent;
        resources["WindowCloseHoverForegroundBrush"] = classic ? ToBrush("#111111")
            : xp || mac || p.Id is "nord" or "dracula" ? Brushes.White : adwaita ? primaryText : primaryText;
        resources["WindowClosePressedForegroundBrush"] = p.Id is "light" or "dark" ? accentText
            : xp || mac || p.Id is "nord" or "dracula" ? Brushes.White : classic ? ToBrush("#111111") : primaryText;
        resources["WindowCloseCornerRadius"] = classic ? new CornerRadius(0)
            : xp ? new CornerRadius(3) : mac || adwaita ? new CornerRadius(6) : new CornerRadius(p.Id is "light" or "dark" ? 3 : 4);

        // Checkbox chrome: Classic and XP keep a white sunken-looking box with ink checks.
        resources["CheckBoxCornerRadius"] = classic ? new CornerRadius(0)
            : xp ? new CornerRadius(1) : mac || adwaita ? new CornerRadius(4) : new CornerRadius(3);
        resources["CheckBoxGlyphSize"] = classic ? 14d : xp ? 16d : 18d;
        resources["CheckBoxBackgroundBrush"] = classic || xp ? Brushes.White : surface;
        resources["CheckBoxBorderBrush"] = classic ? ToBrush("#000000") : xp ? ToBrush("#003C74") : appBorder;
        resources["CheckBoxHoverBorderBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#E68B2C") : mac || adwaita ? accent : accent;
        resources["CheckBoxCheckedBackgroundBrush"] = classic || xp ? Brushes.White : accent;
        resources["CheckBoxCheckedBorderBrush"] = classic ? ToBrush("#000000") : xp ? ToBrush("#003C74") : accent;
        resources["CheckBoxCheckBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#007A00") : accentText;

        // Slider chrome: white knobs for macOS/Adwaita, green-edged Luna thumbs, beveled Classic thumbs.
        resources["SliderTrackHeight"] = adwaita ? 4d : 4d;
        resources["SliderTrackCornerRadius"] = new CornerRadius(classic ? 0 : adwaita ? 3 : 2);
        resources["SliderTrackBrush"] = classic ? ToBrush("#808080")
            : xp ? ToBrush("#C9C7BA") : mac ? ToBrush("#D3D3D8") : adwaita ? ToBrush("#C0BFBC") : appBorder;
        resources["SliderFillBrush"] = classic ? ToBrush("#000080") : xp ? ToBrush("#13920D") : accent;
        resources["SliderThumbWidth"] = classic || xp ? 11d : mac || adwaita ? 18d : 14d;
        resources["SliderThumbHeight"] = classic || xp ? 20d : mac || adwaita ? 18d : 14d;
        resources["SliderThumbCornerRadius"] = classic ? new CornerRadius(0)
            : xp ? new CornerRadius(2) : new CornerRadius(mac || adwaita ? 9 : 7);
        resources["SliderThumbBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFFFF", 0), ("#F4F3EE", 0.55), ("#D9D5C9", 1))
            : Brushes.White;
        resources["SliderThumbBorderBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#13920D") : mac || adwaita ? ToBrush("#C6C5C3") : appBorder;
        resources["SliderThumbHoverBorderBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#E68B2C") : mac || adwaita ? ToBrush("#8E8E93") : accent;

        // Scrollbar chrome: thin overlay for modern themes, native-like 3D scrollbars for Classic/XP.
        resources["ScrollBarOverlayMode"] = !classic && !xp;
        resources["ScrollBarWidth"] = classic ? 16d : xp ? 17d : adwaita ? 8d : 10d;
        resources["ScrollBarButtonSize"] = new GridLength(classic ? 16d : xp ? 17d : 0d);
        resources["ScrollBarTrackBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#F7F6F1", 0), ("#E6E3D7", 1)) : Brushes.Transparent;
        resources["ScrollBarThumbBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#DCE9FF", 0), ("#A9C4F3", 0.5), ("#7FA3E8", 1)) : mutedText;
        resources["ScrollBarThumbHoverBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#EEF5FF", 0), ("#C2D8FA", 0.5), ("#96B5ED", 1)) : primaryText;
        resources["ScrollBarThumbBorderBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#6487DC") : Brushes.Transparent;
        resources["ScrollBarThumbBorderThickness"] = classic || xp ? new Thickness(1) : new Thickness(0);
        resources["ScrollBarThumbCornerRadius"] = classic ? new CornerRadius(0)
            : xp ? new CornerRadius(2) : new CornerRadius(3);
        resources["ScrollBarThumbMargin"] = classic || xp ? new Thickness(1) : new Thickness(2, 1, 2, 1);
        resources["ScrollBarLineButtonBackgroundBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFFFF", 0), ("#ECE9D8", 1)) : Brushes.Transparent;
        resources["ScrollBarLineButtonHoverBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#FFFFFF", 0), ("#FFF1C2", 1)) : Brushes.Transparent;
        resources["ScrollBarLineButtonPressedBrush"] = classic ? ToBrush("#C0C0C0")
            : xp ? Gradient(("#D6D2C2", 0), ("#C0BCB0", 1)) : Brushes.Transparent;
        resources["ScrollBarLineButtonBorderBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#7F9DB9") : Brushes.Transparent;
        resources["ScrollBarLineButtonGlyphBrush"] = classic ? ToBrush("#000000")
            : xp ? ToBrush("#1B4C8C") : Brushes.Transparent;
        resources["InputCornerRadius"] = new CornerRadius(classic ? 0 : xp ? 1 : mac || adwaita ? 6 : p.Id == "light" ? 3 : 4);
        resources["InputFocusBorderBrush"] = classic ? ToBrush("#808080") : xp ? ToBrush("#003C74") : accent;
        resources["ComboBoxArrowBrush"] = classic ? ToBrush("#000000") : xp ? ToBrush("#003C74")
            : mac ? ToBrush("#5E5E65") : adwaita ? ToBrush("#5E5C64") : primaryText;

        // Menus, tooltips, and progress bars follow the same OS chrome.
        resources["MenuBackgroundBrush"] = classic ? ToBrush("#C0C0C0") : xp ? Brushes.White : surface;
        resources["MenuForegroundBrush"] = primaryText;
        resources["MenuBorderBrush"] = classic ? Brushes.Black : xp ? ToBrush("#808080")
            : mac ? ToBrush("#C6C6CC") : adwaita ? ToBrush("#D6D6D8") : appBorder;
        resources["MenuHighlightBackgroundBrush"] = classic ? ToBrush("#000080") : xp ? ToBrush("#316AC5") : accent;
        resources["MenuHighlightForegroundBrush"] = classic || xp ? Brushes.White : accentText;
        resources["MenuCornerRadius"] = classic || xp ? new CornerRadius(0) : mac || adwaita ? new CornerRadius(6) : new CornerRadius(4);
        resources["MenuPadding"] = classic || xp ? new Thickness(2) : new Thickness(4);
        resources["MenuSeparatorBrush"] = classic ? ToBrush("#808080") : xp ? ToBrush("#D0D0BF") : appBorder;
        resources["ToolTipBackgroundBrush"] = classic || xp ? ToBrush("#FFFFE1") : surface;
        resources["ToolTipForegroundBrush"] = primaryText;
        resources["ToolTipBorderBrush"] = classic ? Brushes.Black : xp ? ToBrush("#808080") : appBorder;
        resources["ToolTipCornerRadius"] = classic || xp ? new CornerRadius(0) : mac || adwaita ? new CornerRadius(6) : new CornerRadius(4);
        resources["ProgressBarBackgroundBrush"] = classic ? ToBrush("#C0C0C0") : xp ? ToBrush("#E6E3D8") : appBorder;
        resources["ProgressBarForegroundBrush"] = classic ? ToBrush("#000080")
            : xp ? Gradient(("#7BE37B", 0), ("#2EB82E", 0.5), ("#13920D", 1)) : accent;
        resources["ProgressBarCornerRadius"] = classic ? new CornerRadius(0) : xp ? new CornerRadius(2) : new CornerRadius(3);

        // Reminder toast card: full theme header/body shaping.
        double popupRadius = classic ? 0 : xp ? 6 : mac ? 10 : adwaita ? 12 : p.Id is "light" or "dark" ? 12 : 10;
        resources["PopupCornerRadius"] = new CornerRadius(popupRadius);
        resources["PopupHeaderCornerRadius"] = new CornerRadius(Math.Max(0, popupRadius - 1), Math.Max(0, popupRadius - 1), 0, 0);
    }

    /// <summary>Builds a frozen vertical gradient brush from color/offset pairs.</summary>
    /// <param name="stops">Color string and relative offset pairs from top to bottom.</param>
    /// <returns>A frozen <see cref="LinearGradientBrush"/>.</returns>
    private static Brush Gradient(params (string Color, double Offset)[] stops) =>
        BuildGradient(stops, new Point(0.5, 0), new Point(0.5, 1));

    /// <summary>Builds a frozen horizontal gradient brush from color/offset pairs.</summary>
    /// <param name="stops">Color string and relative offset pairs from left to right.</param>
    /// <returns>A frozen <see cref="LinearGradientBrush"/>.</returns>
    private static Brush HorizontalGradient(params (string Color, double Offset)[] stops) =>
        BuildGradient(stops, new Point(0, 0.5), new Point(1, 0.5));

    /// <summary>Builds a frozen linear gradient from explicit start/end points.</summary>
    /// <param name="stops">Color string and relative offset pairs.</param>
    /// <param name="start">Start point in relative coordinates.</param>
    /// <param name="end">End point in relative coordinates.</param>
    /// <returns>A frozen brush.</returns>
    private static Brush BuildGradient((string Color, double Offset)[] stops, Point start, Point end)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach ((string color, double offset) in stops)
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(color)!, offset));
        brush.Freeze();
        return brush;
    }

    /// <summary>Converts a hex color string to a frozen solid-color brush.</summary>
    /// <param name="color">Color string in a format understood by ColorConverter.</param>
    /// <returns>A frozen brush for the color.</returns>
    internal static System.Windows.Media.Brush ToBrush(string color)
    {
        var brush = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }
}
