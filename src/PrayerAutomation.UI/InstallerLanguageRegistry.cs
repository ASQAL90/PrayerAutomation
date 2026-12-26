using System.IO;
using System.Security;
using Microsoft.Win32;

namespace PrayerAutomation.UI;

/// <summary>
/// Keeps the NSIS uninstaller language in sync with the active application language. Only codes
/// compiled into the installed installer are written; downloaded language packs unknown to the
/// installer leave the previous uninstaller language unchanged.
/// </summary>
internal static class InstallerLanguageRegistry
{
    internal const string DefaultSubKeyPath = @"Software\AyoJamaah";
    internal const string LanguageValueName = "InstallerLanguage";
    internal const string SupportedLanguagesValueName = "InstallerLanguages";
    private static readonly string[] BuiltInLanguages = ["id", "en"];

    /// <summary>
    /// Maps an app language code to the exact code token registered by the installer, or null when
    /// the code is invalid or not available in the installer's compiled language tables.
    /// </summary>
    internal static string? ResolveInstallerLanguage(string? appLanguageCode, string? supportedLanguages)
    {
        if (!LocalizationService.IsValidLanguageCode(appLanguageCode)) return null;
        string requested = appLanguageCode!.Trim();
        foreach (string candidate in ParseSupportedLanguages(supportedLanguages))
        {
            if (string.Equals(candidate, requested, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return null;
    }

    private static string[] ParseSupportedLanguages(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [.. BuiltInLanguages];
        var result = new List<string>();
        foreach (string raw in value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!LocalizationService.IsValidLanguageCode(raw)) continue;
            string candidate = raw.Trim();
            if (result.Contains(candidate, StringComparer.OrdinalIgnoreCase)) continue;
            result.Add(candidate);
        }
        return result.Count == 0 ? [.. BuiltInLanguages] : [.. result];
    }

    /// <summary>
    /// Writes <c>InstallerLanguage</c> when the active app language is supported by the installed
    /// installer. Returns true when the stored value already matches or was updated, false when the
    /// app is portable/uninstalled, the language is unsupported, or the registry cannot be opened.
    /// </summary>
    internal static bool Sync(string? appLanguageCode, string subKeyPath = DefaultSubKeyPath)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: true);
        if (key is null) return false;
        string? current = key.GetValue(LanguageValueName) as string;
        string? supportedValue = key.GetValue(SupportedLanguagesValueName) as string;
        if (string.IsNullOrWhiteSpace(current) && string.IsNullOrWhiteSpace(supportedValue))
            return false;
        string? target = ResolveInstallerLanguage(appLanguageCode, supportedValue);
        if (target is null) return false;
        if (string.Equals(current, target, StringComparison.Ordinal)) return true;
        key.SetValue(LanguageValueName, target, RegistryValueKind.String);
        return true;
    }
}
