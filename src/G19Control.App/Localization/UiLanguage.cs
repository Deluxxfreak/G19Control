using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace G19Control.App.Localization;

/// <summary>
/// Two-language UI service. German stays in XAML/code as the source of truth; the English
/// translations live in the embedded <c>Localization/en.txt</c>. A WPF class handler on
/// <see cref="FrameworkElement.LoadedEvent"/> binds text properties, so windows opened later and
/// status strings written from code-behind are translated without wrapping every assignment.
/// </summary>
internal static class UiLanguage
{
    public const string German = "de";
    public const string English = "en";

    private static readonly DependencyProperty StatesProperty = DependencyProperty.RegisterAttached(
        "States",
        typeof(Dictionary<DependencyProperty, TranslationState>),
        typeof(UiLanguage),
        new PropertyMetadata(null));

    private static readonly DependencyProperty[] TextProperties =
    [
        TextBlock.TextProperty,
        ContentControl.ContentProperty,
        HeaderedContentControl.HeaderProperty,
        Window.TitleProperty,
    ];

    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
    private static readonly List<KeyValuePair<string, string>> Phrases = [];
    private static readonly List<WeakReference<DependencyObject>> BoundElements = [];

    private static string _current = German;
    private static bool _hooksRegistered;

    /// <summary>Raised after the culture or the dictionary selection changed.</summary>
    public static event Action? Changed;

    public static string Current => _current;

    /// <summary>Maps "de"/"de-DE"/"deutsch" and "en"/"en-US"/"english" to a supported code.</summary>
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

    /// <summary>
    /// Resolves an option to a supported language. An empty value follows the Windows UI culture
    /// so an English system starts in English out of the box.
    /// </summary>
    public static string Resolve(string? language) =>
        Normalize(language) ?? (Normalize(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) ?? German);

    /// <summary>Must be called once before the first window is created.</summary>
    public static void Initialize(string? language)
    {
        LoadDictionary();
        RegisterHooks();
        Apply(Resolve(language));
    }

    public static void SetLanguage(string? language)
    {
        var normalized = Normalize(language);
        if (normalized is not null && normalized != _current)
            Apply(normalized);
    }

    /// <summary>Translates one source string; German is returned unchanged.</summary>
    public static string T(string source)
    {
        if (string.IsNullOrEmpty(source) || _current == German)
            return source;

        if (Exact.TryGetValue(source, out var translated))
            return translated;

        // Composite status strings carry values (PID, page, duration, ...). Translate the known
        // German fragments inside them instead of requiring a template at every call site.
        foreach (var phrase in Phrases)
            source = source.Replace(phrase.Key, phrase.Value, StringComparison.Ordinal);

        return source;
    }

    private static void Apply(string language)
    {
        _current = language;

        var culture = CultureInfo.GetCultureInfo(language == English ? "en-US" : "de-DE");
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;

        Changed?.Invoke();
    }

    private static void RegisterHooks()
    {
        if (_hooksRegistered)
            return;

        _hooksRegistered = true;
        EventManager.RegisterClassHandler(
            typeof(FrameworkElement),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnElementLoaded));
        Changed += OnLanguageChanged;
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            Bind(element, []);
    }

    private static void Bind(DependencyObject element, HashSet<DependencyObject> visited)
    {
        if (!visited.Add(element))
            return;

        foreach (var property in TextProperties)
        {
            if (BindingOperations.IsDataBound(element, property)
                || element.GetValue(property) is not string source)
                continue;

            var states = GetStates(element);
            if (!states.ContainsKey(property))
            {
                var state = new TranslationState { Source = source, Applied = T(source) };
                states.Add(property, state);
                BoundElements.Add(new WeakReference<DependencyObject>(element));
                Watch(element, property);
                SetValue(element, property, state.Applied, state);
            }
        }

        // Tooltips are plain strings in this app and are not part of the visual tree.
        if (!BindingOperations.IsDataBound(element, ToolTipService.ToolTipProperty)
            && element.GetValue(ToolTipService.ToolTipProperty) is string tip)
        {
            element.SetValue(ToolTipService.ToolTipProperty, T(tip));
        }

        if (element is Visual visual)
        {
            var count = VisualTreeHelper.GetChildrenCount(visual);
            for (var i = 0; i < count; i++)
                Bind(VisualTreeHelper.GetChild(visual, i), visited);
        }

        foreach (var child in LogicalTreeHelper.GetChildren(element))
        {
            if (child is DependencyObject childObject)
                Bind(childObject, visited);
        }
    }

    private static void Watch(DependencyObject element, DependencyProperty property)
    {
        var owner = property == ToolTipService.ToolTipProperty ? typeof(ToolTipService) : element.GetType();
        var descriptor = DependencyPropertyDescriptor.FromProperty(property, owner);
        descriptor?.AddValueChanged(element, (_, _) => OnValueChanged(element, property));
    }

    private static void OnValueChanged(DependencyObject element, DependencyProperty property)
    {
        var states = GetStates(element);
        if (!states.TryGetValue(property, out var state) || state.Updating)
            return;

        // Our own write already has the translated value stored in Applied.
        if (element.GetValue(property) is not string value || Equals(value, state.Applied))
            return;

        state.Source = value;
        state.Applied = T(value);
        SetValue(element, property, state.Applied, state);
    }

    private static void OnLanguageChanged()
    {
        foreach (var weak in BoundElements.ToList())
        {
            if (!weak.TryGetTarget(out var element))
            {
                BoundElements.Remove(weak);
                continue;
            }

            foreach (var (property, state) in GetStates(element))
            {
                state.Applied = T(state.Source);
                SetValue(element, property, state.Applied, state);
            }
        }
    }

    private static void SetValue(DependencyObject element, DependencyProperty property, string value, TranslationState state)
    {
        if (Equals(element.GetValue(property), value))
            return;

        state.Updating = true;
        try
        {
            element.SetValue(property, value);
        }
        finally
        {
            state.Updating = false;
        }
    }

    private static Dictionary<DependencyProperty, TranslationState> GetStates(DependencyObject element)
    {
        if (element.GetValue(StatesProperty) is Dictionary<DependencyProperty, TranslationState> states)
            return states;

        states = [];
        element.SetValue(StatesProperty, states);
        return states;
    }

    private static void LoadDictionary()
    {
        Exact.Clear();
        Phrases.Clear();

        using var stream = typeof(UiLanguage).Assembly
            .GetManifestResourceStream("G19Control.App.Localization.en.txt");
        if (stream is null)
            return;

        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            var phrase = line[0] == '~';
            var content = phrase ? line[1..] : line;
            // Tab-separated: German source strings contain '=' themselves (e.g. "M1 = zurück").
            var separator = content.IndexOf('\t');
            if (separator <= 0)
                continue;

            var key = Unescape(content[..separator]);
            var value = Unescape(content[(separator + 1)..]);

            if (phrase)
                Phrases.Add(new KeyValuePair<string, string>(key, value));
            else
                Exact[key] = value;
        }

        // Longest first, so "LGS läuft weiter" wins over "läuft".
        Phrases.Sort((left, right) => right.Key.Length.CompareTo(left.Key.Length));
    }

    private static string Unescape(string value) => value.Replace("\\n", "\n", StringComparison.Ordinal);

    private sealed class TranslationState
    {
        public string Source { get; set; } = string.Empty;
        public string Applied { get; set; } = string.Empty;
        public bool Updating { get; set; }
    }
}
