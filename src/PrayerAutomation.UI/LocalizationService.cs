using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrayerAutomation.UI;

/// <summary>One selectable application language, built in or supplied by a downloaded language pack.</summary>
internal sealed record LanguageOption(
    string Code,
    string NativeName,
    string EnglishName,
    string Culture,
    string FlagFileName,
    string? FlagPath,
    bool IsBuiltIn,
    string Version,
    string Translator);

/// <summary>Localized text for one dzikir/doa entry; Arabic and Latin are never part of a pack.</summary>
internal sealed record DzikirDoaTranslation(string? Meaning, string? Note, string? EntryTitle, string? SourceTitle = null);

/// <summary>
/// Resolves user-facing text for the active language. The Indonesian text is the canonical key;
/// English and downloaded language packs map each key to a translation. Missing entries fall back
/// to English and then to the Indonesian source so a partial pack never leaves blank UI.
/// </summary>
internal static class LocalizationService
{
    private const string ManifestResource = "PrayerAutomation.UI.Localization.languages.json";
    private const string EnglishStringsResource = "PrayerAutomation.UI.Localization.strings.en.json";
    private const string IndonesianStringsResource = "PrayerAutomation.UI.Localization.strings.id.json";
    private const string EnglishDzikirResource = "PrayerAutomation.UI.Localization.dzikir-doa.en.json";
    private const string EnglishPatternsResource = "PrayerAutomation.UI.Localization.patterns.en.json";
    private const string EnglishPhrasesResource = "PrayerAutomation.UI.Localization.phrases.en.json";

    private static readonly object Sync = new();
    private static readonly Regex CodePattern = new("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static Dictionary<string, string> _english = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _indonesian = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _current = new(StringComparer.Ordinal);
    private static Dictionary<string, DzikirDoaTranslation> _currentDzikir = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, DzikirDoaTranslation> _englishDzikir = new(StringComparer.OrdinalIgnoreCase);
    private static List<PatternTranslation> _currentPatterns = [];
    private static List<PatternTranslation> _englishPatterns = [];
    private static List<KeyValuePair<string, string>> _currentPhrases = [];
    private static List<KeyValuePair<string, string>> _englishPhrases = [];
    private static Dictionary<string, string> _reverseCurrent = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _reverseEnglish = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> TranslationCache = new(StringComparer.Ordinal);
    private const int TranslationCacheLimit = 8192;
    private static List<LanguageOption> _builtIn = [];
    private static List<LanguageOption> _installed = [];
    private static bool _initialized;

    /// <summary>Currently active language code.</summary>
    internal static string CurrentLanguage { get; private set; } = "id";

    /// <summary>Culture used for dates, numbers, and placeholder formatting.</summary>
    internal static CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("id-ID");

    /// <summary>Folder holding downloaded language packs; defaults to %APPDATA%\PrayerAutomation\languages.</summary>
    internal static string LanguagesDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrayerAutomation", "languages");

    /// <summary>Raised after the active language, strings, and culture have changed.</summary>
    internal static event Action? LanguageChanged;

    /// <summary>All languages currently offered to the user (built-in first, then installed packs).</summary>
    internal static IReadOnlyList<LanguageOption> AvailableLanguages
    {
        get
        {
            EnsureInitialized();
            return [.. _builtIn, .. _installed];
        }
    }

    /// <summary>Loads the built-in manifest and installed packs, then activates the requested language.</summary>
    /// <param name="languageCode">Language to activate; null or unknown falls back to Indonesian.</param>
    /// <param name="languagesDirectory">Optional override of the installed-pack directory.</param>
    internal static void Initialize(string? languageCode = null, string? languagesDirectory = null)
    {
        lock (Sync)
        {
            if (languagesDirectory is not null) LanguagesDirectory = languagesDirectory;
            LoadBuiltInData();
            RefreshInstalledLanguagesCore();
            _initialized = true;
            string target = FindOption(languageCode ?? "id")?.Code ?? "id";
            ApplyLanguageCore(target, raiseEvent: false);
        }
    }

    /// <summary>Reloads installed packs from disk without changing the active language when still available.</summary>
    internal static void RefreshInstalledLanguages()
    {
        lock (Sync)
        {
            EnsureInitializedCore();
            RefreshInstalledLanguagesCore();
            if (FindOption(CurrentLanguage) is null) ApplyLanguageCore("id", raiseEvent: true);
        }
    }

    /// <summary>Returns true when the code identifies a valid language pack code (not necessarily installed).</summary>
    internal static bool IsValidLanguageCode(string? code) =>
        !string.IsNullOrWhiteSpace(code) && CodePattern.IsMatch(code.Trim());

    /// <summary>Finds a built-in or installed language by code.</summary>
    internal static LanguageOption? FindOption(string? code)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(code)) return null;
        string normalized = code.Trim();
        foreach (LanguageOption option in _builtIn)
            if (string.Equals(option.Code, normalized, StringComparison.OrdinalIgnoreCase)) return option;
        foreach (LanguageOption option in _installed)
            if (string.Equals(option.Code, normalized, StringComparison.OrdinalIgnoreCase)) return option;
        return null;
    }

    /// <summary>Switches the active language. Returns false when the language is not available.</summary>
    internal static bool SetLanguage(string? languageCode)
    {
        lock (Sync)
        {
            EnsureInitializedCore();
            LanguageOption? option = FindOption(languageCode);
            if (option is null) return false;
            if (string.Equals(option.Code, CurrentLanguage, StringComparison.OrdinalIgnoreCase)) return true;
            ApplyLanguageCore(option.Code, raiseEvent: true);
            return true;
        }
    }

    /// <summary>Translates a canonical Indonesian string for the active language.</summary>
    internal static string T(string? source)
    {
        if (string.IsNullOrEmpty(source)) return source ?? string.Empty;
        if (string.Equals(CurrentLanguage, "id", StringComparison.OrdinalIgnoreCase)) return source;
        if (TranslationCache.TryGetValue(source, out string? cached)) return cached;
        string result = TranslateCore(source);
        if (TranslationCache.Count >= TranslationCacheLimit) TranslationCache.Clear();
        TranslationCache.TryAdd(source, result);
        return result;
    }

    private static string TranslateCore(string source)
    {
        if (_current.TryGetValue(source, out string? translated) && !string.IsNullOrWhiteSpace(translated)) return translated;
        string? pattern = TranslateWithPatterns(source, _currentPatterns);
        if (pattern is not null) return pattern;
        string? phrased = TranslateWithPhrases(source, _currentPhrases);
        if (phrased is not null) return phrased;
        bool englishActive = string.Equals(CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);
        if (!englishActive)
        {
            if (_english.TryGetValue(source, out string? fallback) && !string.IsNullOrWhiteSpace(fallback)) return fallback;
            pattern = TranslateWithPatterns(source, _englishPatterns);
            if (pattern is not null) return pattern;
            phrased = TranslateWithPhrases(source, _englishPhrases);
            if (phrased is not null) return phrased;
        }
        // A code path may assign an already-translated value; keep it untouched.
        if (_reverseCurrent.ContainsKey(source)) return source;
        return source;
    }

    /// <summary>Finds the canonical source for a value that is already the active translation.</summary>
    internal static string? FindSourceForTranslation(string? value)
    {
        if (string.IsNullOrEmpty(value) || string.Equals(CurrentLanguage, "id", StringComparison.OrdinalIgnoreCase)) return null;
        return _reverseCurrent.TryGetValue(value, out string? source) ? source : null;
    }

    private static string? TranslateWithPatterns(string source, List<PatternTranslation> patterns)
    {
        foreach (PatternTranslation pattern in patterns)
        {
            Match match = pattern.Regex.Match(source);
            if (!match.Success) continue;
            string result = pattern.Target;
            for (int i = 0; i < pattern.PlaceholderCount; i++)
                result = result.Replace("{" + i + "}", match.Groups[i + 1].Value, StringComparison.Ordinal);
            return result;
        }
        return null;
    }

    private sealed record PatternTranslation(Regex Regex, string Target, int PlaceholderCount);

    private static List<PatternTranslation> LoadPatterns(string json)
    {
        var result = new List<PatternTranslation>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("patterns", out JsonElement wrapped) && wrapped.ValueKind == JsonValueKind.Object)
                root = wrapped;
            if (root.ValueKind != JsonValueKind.Object) return result;
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String) continue;
                string key = property.Name;
                string target = property.Value.GetString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(target) || key == target) continue;
                var matches = Regex.Matches(key, @"\{(\d+)\}");
                if (matches.Count == 0)
                {
                    try { result.Add(new PatternTranslation(new Regex("^" + Regex.Escape(key) + "$", RegexOptions.CultureInvariant), target, 0)); }
                    catch (ArgumentException) { }
                    continue;
                }
                var builder = new System.Text.StringBuilder("^");
                int last = 0;
                int expected = 0;
                bool valid = true;
                foreach (Match placeholder in matches)
                {
                    int index;
                    if (!int.TryParse(placeholder.Groups[1].Value, out index) || index != expected) { valid = false; break; }
                    builder.Append(Regex.Escape(key[last..placeholder.Index]));
                    builder.Append("(.+?)");
                    last = placeholder.Index + placeholder.Length;
                    expected++;
                }
                if (!valid) continue;
                builder.Append(Regex.Escape(key[last..])).Append('$');
                try
                {
                    result.Add(new PatternTranslation(new Regex(builder.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant), target, expected));
                }
                catch (ArgumentException) { }
            }
        }
        catch (JsonException) { }
        return result;
    }

    private static string? ReadPatternsResource(string resourceName)
    {
        return ReadResourceText(resourceName);
    }

    private static string? TranslateWithPhrases(string source, List<KeyValuePair<string, string>> phrases)
    {
        if (phrases.Count == 0) return null;
        string result = source;
        bool changed = false;
        foreach (KeyValuePair<string, string> phrase in phrases)
        {
            if (phrase.Key.Length < 3 || !result.Contains(phrase.Key, StringComparison.Ordinal)) continue;
            result = result.Replace(phrase.Key, phrase.Value, StringComparison.Ordinal);
            changed = true;
        }
        return changed ? result : null;
    }

    private static List<KeyValuePair<string, string>> LoadPhrases(string? json)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            foreach (JsonProperty property in doc.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String) continue;
                string value = property.Value.GetString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(property.Name) || string.IsNullOrWhiteSpace(value) ||
                    string.Equals(property.Name, value, StringComparison.Ordinal)) continue;
                result.Add(new KeyValuePair<string, string>(property.Name, value));
            }
        }
        catch (JsonException) { }
        result.Sort((left, right) => right.Key.Length.CompareTo(left.Key.Length));
        return result;
    }

    private static List<KeyValuePair<string, string>> LoadPackPhrases(string path)
    {
        try
        {
            string json = File.ReadAllText(path);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("phrases", out JsonElement phrases) && phrases.ValueKind == JsonValueKind.Object)
                return LoadPhrases(phrases.GetRawText());
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        return [];
    }

    /// <summary>Translates a template and formats it with the active culture.</summary>
    internal static string Format(string source, params object?[] args)
    {
        string template = T(source);
        try
        {
            return string.Format(CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return source;
        }
    }

    /// <summary>Translates a source string for an explicit language code without changing the active language.</summary>
    internal static string TranslateForLanguage(string? languageCode, string? source)
    {
        if (string.IsNullOrEmpty(source)) return source ?? string.Empty;
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(languageCode) || string.Equals(languageCode, "id", StringComparison.OrdinalIgnoreCase))
            return source;
        if (string.Equals(languageCode, CurrentLanguage, StringComparison.OrdinalIgnoreCase))
            return T(source);
        if (string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase))
            return _english.TryGetValue(source, out string? english) && !string.IsNullOrWhiteSpace(english) ? english : source;
        LanguageOption? option = FindOption(languageCode);
        if (option is { IsBuiltIn: false, FlagPath: not null })
        {
            string? dir = Path.GetDirectoryName(option.FlagPath);
            string? stringsPath = dir is null ? null : Path.Combine(dir, "strings.json");
            if (stringsPath is not null)
            {
                Dictionary<string, string>? pack = ReadStringMapFile(stringsPath);
                if (pack is not null && pack.TryGetValue(source, out string? translated) && !string.IsNullOrWhiteSpace(translated))
                    return translated;
            }
        }
        return _english.TryGetValue(source, out string? fallback) && !string.IsNullOrWhiteSpace(fallback) ? fallback : source;
    }

    /// <summary>Returns the dzikir/doa overlay for the active language.</summary>
    internal static DzikirDoaTranslation? GetDzikirTranslation(string entryId)
    {
        if (string.Equals(CurrentLanguage, "id", StringComparison.OrdinalIgnoreCase)) return null;
        if (_currentDzikir.TryGetValue(entryId, out DzikirDoaTranslation? entry)) return entry;
        if (_englishDzikir.TryGetValue(entryId, out DzikirDoaTranslation? fallback)) return fallback;
        return null;
    }

    /// <summary>Loads the dzikir/doa overlay for an explicit language code (used by catalog loading/tests).</summary>
    internal static IReadOnlyDictionary<string, DzikirDoaTranslation> GetDzikirOverlayForLanguage(string? languageCode)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(languageCode) || string.Equals(languageCode, "id", StringComparison.OrdinalIgnoreCase))
            return new Dictionary<string, DzikirDoaTranslation>();
        string normalized = languageCode.Trim();
        if (string.Equals(normalized, "en", StringComparison.OrdinalIgnoreCase)) return _englishDzikir;
        LanguageOption? option = FindOption(normalized);
        if (option is { IsBuiltIn: false, FlagPath: not null })
        {
            string? dir = Path.GetDirectoryName(option.FlagPath);
            if (dir is not null)
            {
                string path = Path.Combine(dir, "dzikir-doa.json");
                if (File.Exists(path))
                {
                    try { return ReadDzikirOverlay(File.ReadAllText(path)); }
                    catch (Exception ex) when (ex is IOException or JsonException) { }
                }
            }
        }
        return _englishDzikir;
    }

    private static void EnsureInitialized()
    {
        if (_initialized) return;
        lock (Sync)
        {
            if (_initialized) return;
            LoadBuiltInData();
            RefreshInstalledLanguagesCore();
            _initialized = true;
            ApplyLanguageCore("id", raiseEvent: false);
        }
    }

    private static void EnsureInitializedCore()
    {
        if (_initialized) return;
        LoadBuiltInData();
        RefreshInstalledLanguagesCore();
        _initialized = true;
        ApplyLanguageCore("id", raiseEvent: false);
    }

    private static void LoadBuiltInData()
    {
        _builtIn = [];
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ManifestResource);
            if (stream is not null)
            {
                BuiltInManifest? manifest = JsonSerializer.Deserialize<BuiltInManifest>(stream, JsonOptions);
                if (manifest?.Languages is not null)
                {
                    foreach (BuiltInLanguage item in manifest.Languages)
                    {
                        if (!IsValidLanguageCode(item.Code) || string.IsNullOrWhiteSpace(item.NativeName)) continue;
                        _builtIn.Add(new LanguageOption(
                            item.Code!, item.NativeName!, string.IsNullOrWhiteSpace(item.EnglishName) ? item.NativeName! : item.EnglishName!,
                            string.IsNullOrWhiteSpace(item.Culture) ? item.Code! : item.Culture!,
                            string.IsNullOrWhiteSpace(item.Flag) ? item.Code + ".png" : item.Flag!,
                            FlagPath: null, IsBuiltIn: true, Version: "1.0.0", Translator: "Ayo Jama'ah!"));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        if (_builtIn.Count == 0)
        {
            _builtIn.Add(new LanguageOption("id", "Bahasa Indonesia", "Indonesian", "id-ID", "id.png", null, true, "1.0.0", "Ayo Jama'ah!"));
            _builtIn.Add(new LanguageOption("en", "English", "English", "en-US", "en.png", null, true, "1.0.0", "Ayo Jama'ah!"));
        }
        _indonesian = ReadStringMapResource(IndonesianStringsResource) ?? new(StringComparer.Ordinal);
        _english = ReadStringMapResource(EnglishStringsResource) ?? new(StringComparer.Ordinal);
        _reverseEnglish = BuildReverse(_english);
        string? englishPatternsJson = ReadPatternsResource(EnglishPatternsResource);
        _englishPatterns = englishPatternsJson is null ? [] : LoadPatterns(englishPatternsJson);
        // Prefer the most specific template (longest literal text) over broad ones such as "Versi {0}".
        _englishPatterns = _englishPatterns
            .OrderByDescending(pattern => pattern.Regex.ToString().Length)
            .ToList();
        _englishPhrases = LoadPhrases(ReadPatternsResource(EnglishPhrasesResource));
        string? englishDzikirJson = ReadResourceText(EnglishDzikirResource);
        _englishDzikir = englishDzikirJson is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : ReadDzikirOverlay(englishDzikirJson);
    }

    private static void RefreshInstalledLanguagesCore()
    {
        _installed = [];
        try
        {
            foreach (LanguagePackInfo pack in LanguagePackService.ReadInstalledPacks(LanguagesDirectory))
            {
                if (!IsValidLanguageCode(pack.Code)) continue;
                if (_builtIn.Any(b => string.Equals(b.Code, pack.Code, StringComparison.OrdinalIgnoreCase))) continue;
                string flagPath = Path.Combine(pack.DirectoryPath, "flag.png");
                _installed.Add(new LanguageOption(pack.Code, pack.NativeName, pack.EnglishName, pack.Culture,
                    "flag.png", flagPath, IsBuiltIn: false, pack.Version, pack.Translator));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private static void ApplyLanguageCore(string code, bool raiseEvent)
    {
        LanguageOption? option = FindOption(code) ?? FindOption("id") ?? new LanguageOption("id", "Bahasa Indonesia", "Indonesian", "id-ID", "id.png", null, true, "1.0.0", "Ayo Jama'ah!");
        Dictionary<string, string> current;
        if (string.Equals(option.Code, "id", StringComparison.OrdinalIgnoreCase))
        {
            current = new Dictionary<string, string>(StringComparer.Ordinal);
        }
        else if (string.Equals(option.Code, "en", StringComparison.OrdinalIgnoreCase))
        {
            current = _english;
        }
        else
        {
            current = new Dictionary<string, string>(_english, StringComparer.Ordinal);
            string? dir = option.FlagPath is null ? null : Path.GetDirectoryName(option.FlagPath);
            string? path = dir is null ? null : Path.Combine(dir, "strings.json");
            if (path is not null && File.Exists(path))
            {
                Dictionary<string, string>? packStrings = ReadStringMapFile(path);
                if (packStrings is not null)
                {
                    foreach (KeyValuePair<string, string> pair in packStrings)
                        if (!string.IsNullOrWhiteSpace(pair.Value)) current[pair.Key] = pair.Value;
                }
            }
        }
        CurrentLanguage = option.Code;
        _current = current;
        TranslationCache.Clear();
        _reverseCurrent = BuildReverse(current);
        if (string.Equals(option.Code, "en", StringComparison.OrdinalIgnoreCase))
        {
            _currentPatterns = _englishPatterns;
            _currentPhrases = _englishPhrases;
        }
        else if (string.Equals(option.Code, "id", StringComparison.OrdinalIgnoreCase))
        {
            _currentPatterns = [];
            _currentPhrases = [];
        }
        else
        {
            string? dir = option.FlagPath is null ? null : Path.GetDirectoryName(option.FlagPath);
            string? patternsPath = dir is null ? null : Path.Combine(dir, "strings.json");
            _currentPatterns = patternsPath is not null && File.Exists(patternsPath)
                ? LoadPatterns(File.ReadAllText(patternsPath))
                : [];
            _currentPhrases = patternsPath is not null && File.Exists(patternsPath)
                ? LoadPackPhrases(patternsPath)
                : [];
        }
        try { CurrentCulture = CultureInfo.GetCultureInfo(option.Culture); }
        catch (CultureNotFoundException) { CurrentCulture = CultureInfo.GetCultureInfo("id-ID"); }
        CultureInfo.DefaultThreadCurrentCulture = CurrentCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CurrentCulture;
        Thread.CurrentThread.CurrentCulture = CurrentCulture;
        Thread.CurrentThread.CurrentUICulture = CurrentCulture;
        _currentDzikir = new Dictionary<string, DzikirDoaTranslation>(GetDzikirOverlayForLanguage(option.Code), StringComparer.OrdinalIgnoreCase);
        _initialized = true;
        if (raiseEvent) LanguageChanged?.Invoke();
    }

    private static Dictionary<string, string> BuildReverse(Dictionary<string, string> map)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> pair in map)
        {
            if (string.IsNullOrWhiteSpace(pair.Value) || string.Equals(pair.Key, pair.Value, StringComparison.Ordinal)) continue;
            result.TryAdd(pair.Value, pair.Key);
        }
        return result;
    }

    private static Dictionary<string, string>? ReadStringMapResource(string resourceName)
    {
        string? text = ReadResourceText(resourceName);
        return text is null ? null : ReadStringMap(text);
    }

    private static string? ReadResourceText(string resourceName)
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static Dictionary<string, string>? ReadStringMapFile(string path)
    {
        try { return ReadStringMap(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    private static Dictionary<string, string> ReadStringMap(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("strings", out JsonElement wrapped) && wrapped.ValueKind == JsonValueKind.Object)
            root = wrapped;
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.ValueKind != JsonValueKind.Object) return result;
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String) continue;
            result[property.Name] = property.Value.GetString() ?? string.Empty;
        }
        return result;
    }

    private static Dictionary<string, DzikirDoaTranslation> ReadDzikirOverlay(string json)
    {
        var result = new Dictionary<string, DzikirDoaTranslation>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return result;
            if (root.TryGetProperty("entries", out JsonElement entries) && entries.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in entries.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.Object) continue;
                    result[property.Name] = new DzikirDoaTranslation(
                        ReadOptionalString(property.Value, "meaning"),
                        ReadOptionalString(property.Value, "note"),
                        ReadOptionalString(property.Value, "entry_title"),
                        ReadOptionalString(property.Value, "source_title"));
                }
            }
        }
        catch (JsonException) { }
        return result;
    }

    private static string? ReadOptionalString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private sealed class BuiltInManifest
    {
        public List<BuiltInLanguage>? Languages { get; set; }
    }

    private sealed class BuiltInLanguage
    {
        public string? Code { get; set; }
        public string? NativeName { get; set; }
        public string? EnglishName { get; set; }
        public string? Culture { get; set; }
        public string? Flag { get; set; }
    }
}
