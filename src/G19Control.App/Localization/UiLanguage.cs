using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using G19Control.Localization;

namespace G19Control.App.Localization;

/// <summary>
/// WPF adapter for the shared <see cref="Translator"/>. German stays in XAML/code as the source
/// of truth; <c>Localization/en.txt</c> is the only English dictionary and is used by the app,
/// installer, bridge and Python plugin alike. A WPF class handler on
/// <see cref="FrameworkElement.LoadedEvent"/> binds text properties, so windows opened later and
/// status strings written from code-behind are translated without wrapping every assignment.
/// </summary>
internal static class UiLanguage
{
    public const string German = Translator.German;
    public const string English = Translator.English;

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

    private static readonly List<WeakReference<DependencyObject>> BoundElements = [];

    private static bool _hooksRegistered;

    /// <summary>Raised after the culture or dictionary selection changed.</summary>
    public static event Action? Changed;

    public static string Current => Translator.Language;

    /// <summary>Maps "de"/"de-DE"/"german" and "en"/"en-US"/"english" to a supported code.</summary>
    public static string? Normalize(string? language) => Translator.Normalize(language);

    /// <summary>Empty values follow the Windows UI culture so English systems start in English.</summary>
    public static string Resolve(string? language) => Translator.Resolve(language);

    /// <summary>Must be called once before the first window is created.</summary>
    public static void Initialize(string? language)
    {
        RegisterHooks();
        Translator.Initialize(language);
    }

    public static void SetLanguage(string? language) => Translator.SetLanguage(language);

    /// <summary>Translates one source string; German is returned unchanged.</summary>
    public static string T(string source) => Translator.T(source);

    /// <summary>Translates an interpolated string via its numbered format before substitution.</summary>
    public static string TFormat(FormattableString source) => Translator.TFormat(source);

    private static void RegisterHooks()
    {
        if (_hooksRegistered)
            return;

        _hooksRegistered = true;
        EventManager.RegisterClassHandler(
            typeof(FrameworkElement),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnElementLoaded));
        Translator.Changed += () => Changed?.Invoke();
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

    private sealed class TranslationState
    {
        public string Source { get; set; } = string.Empty;
        public string Applied { get; set; } = string.Empty;
        public bool Updating { get; set; }
    }
}
