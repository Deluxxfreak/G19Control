using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace G19Control.Localization;

/// <summary>
/// Shared two-language dictionary. German remains the source of truth in code and XAML;
/// <c>Localization/en.txt</c> is the single English dictionary embedded in this assembly.
/// Every G19Control process (app, installer, bridge) uses the same translator so English
/// text is identical everywhere.
/// </summary>
public static class Translator
{
    public const string German = "de";
    public const string English = "en";

    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
    private static readonly List<Phrase> Phrases = [];

    private static string _current = German;
    private static bool _loaded;

    /// <summary>Raised after the language changed so bound UI can refresh.</summary>
    public static event Action? Changed;

    public static string Language => _current;

    /// <summary>Maps "de"/"de-DE"/"german" and "en"/"en-US"/"english" to a supported code.</summary>
    public static string? Normalize(string? language)
    {
        var text = (language ?? string.Empty).Trim().ToLowerInvariant();

        if (text is "en" or "english" || text.StartsWith("en-", StringComparison.Ordinal)
            || text.StartsWith("en_", StringComparison.Ordinal))
            return English;

        if (text is "de" or "deutsch" or "german" || text.StartsWith("de-", StringComparison.Ordinal)
            || text.StartsWith("de_", StringComparison.Ordinal))
            return German;

        return null;
    }

    /// <summary>Falls back to the Windows UI culture, then German.</summary>
    public static string Resolve(string? language) =>
        Normalize(language) ?? Normalize(Environment.GetEnvironmentVariable("G19CONTROL_LANGUAGE"))
        ?? Normalize(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) ?? German;

    /// <summary>Loads the dictionary and applies the resolved language. Safe to call repeatedly.</summary>
    public static void Initialize(string? language)
    {
        LoadDictionary();
        SetLanguage(language);
    }

    public static void SetLanguage(string? language)
    {
        var resolved = Resolve(language);
        if (resolved == _current && _loaded)
            return;

        _current = resolved;
        // Child processes (Python plugins, bridge, installer) inherit the same language.
        Environment.SetEnvironmentVariable("G19CONTROL_LANGUAGE", resolved);
        var culture = CultureInfo.GetCultureInfo(resolved == English ? "en-US" : "de-DE");
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        Changed?.Invoke();
    }

    /// <summary>Translates one German source string, with exact match before phrase rules.</summary>
    public static string T(string source)
    {
        if (string.IsNullOrEmpty(source) || _current == German)
            return source;

        LoadDictionary();
        if (Exact.TryGetValue(source, out var translated))
            return translated;

        // Whole-word rules must not match inside longer words ("aktiv" in "aktivieren").
        foreach (var phrase in Phrases)
            source = phrase.Pattern.Replace(source, _ => phrase.Value);

        return source;
    }

    /// <summary>Format-first helper for interpolated messages: placeholders stay outside the dictionary.</summary>
    public static string Tf(string template, params object?[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, T(template), arguments);

    /// <summary>
    /// Translates an interpolated string by looking up its numbered format (e.g. "Profil {0}")
    /// before substituting values. German returns the original text.
    /// </summary>
    public static string TFormat(FormattableString source) =>
        string.Format(CultureInfo.CurrentCulture, T(source.Format), source.GetArguments());

    private static void LoadDictionary()
    {
        if (_loaded)
            return;
        _loaded = true;

        Exact.Clear();
        Phrases.Clear();

        using var stream = typeof(Translator).Assembly
            .GetManifestResourceStream("G19Control.Localization.en.txt");
        if (stream is null)
            return;

        string raw;
        using (var reader = new StreamReader(stream, Encoding.UTF8))
            raw = reader.ReadToEnd();

        ExportDictionaryForChildren(raw);

        foreach (var line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            var phrase = line[0] == '~';
            var content = phrase ? line[1..] : line;
            var separator = content.IndexOf('\t');
            if (separator <= 0)
                continue;

            var key = Unescape(content[..separator]);
            var value = Unescape(content[(separator + 1)..]);

            if (phrase)
            {
                var wholeWord = char.IsLetterOrDigit(key[0]) && char.IsLetterOrDigit(key[^1]);
                var pattern = wholeWord ? $@"\b{Regex.Escape(key)}\b" : Regex.Escape(key);
                Phrases.Add(new Phrase(key, value, new Regex(pattern, RegexOptions.Compiled)));
            }
            else
            {
                Exact[key] = value;
            }
        }

        // Longest first, so "LGS läuft weiter" wins over "läuft".
        Phrases.Sort((left, right) => right.Key.Length.CompareTo(left.Key.Length));
    }

    /// <summary>
    /// Makes the exact same dictionary available to the Python child process and to support
    /// tooling. The file is regenerated from the embedded resource, never trusted as source.
    /// </summary>
    private static void ExportDictionaryForChildren(string raw)
    {
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                return;

            var directory = Path.Combine(appData, "G19Control", "Localization");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "en.txt");
            var utf8 = new UTF8Encoding(false);
            if (!File.Exists(path) || File.ReadAllText(path, utf8) != raw)
                File.WriteAllText(path, raw, utf8);
        }
        catch
        {
            // A read-only profile must never prevent the application from starting.
        }
    }

    private static string Unescape(string value) => value
        .Replace("\\\\", "\\", StringComparison.Ordinal)
        .Replace("\\\"", "\"", StringComparison.Ordinal)
        .Replace("\\n", "\n", StringComparison.Ordinal)
        .Replace("\\u0020", " ", StringComparison.Ordinal);

    private sealed record Phrase(string Key, string Value, Regex Pattern);
}
