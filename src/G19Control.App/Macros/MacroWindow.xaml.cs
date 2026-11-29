using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using G19Control.App.Localization;
using G19Control.Core.Macros;
using Microsoft.Win32;

namespace G19Control.App.Macros;

/// <summary>
/// Macro editor: list of macros, step tree (with colour branches) and a field editor for the
/// selected step. Recording and playback live here too; persistence and hotkey registration stay
/// in the main window, which owns the library.
/// </summary>
public partial class MacroWindow : Window
{
    private static readonly Brush LeafBrush = Freeze(Color.FromRgb(0xCF, 0xCF, 0xD6));
    private static readonly Brush NestedBrush = Freeze(Color.FromRgb(0xB4, 0xB4, 0xBE));
    private static readonly Brush HeaderBrush = Freeze(Color.FromRgb(0x9F, 0xD8, 0xF5));
    private static readonly Brush MutedBrush = Freeze(Color.FromRgb(0x9A, 0x9A, 0xA2));
    private static readonly Brush DimBrush = Freeze(Color.FromRgb(0x6E, 0x6E, 0x78));

    private readonly MacroLibrary _library;
    private readonly Func<string?> _saved;
    private readonly MacroPlayer _player = new();
    private readonly MacroRecorder _recorder = new();
    private readonly DispatcherTimer _recordTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _captureTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<StepNode> _nodes = [];
    private readonly List<Func<MacroStep, bool>> _appliers = [];

    private Macro? _macro;
    private MacroStep? _editorStep;
    private StepNode? _selected;
    private Action<int, int>? _captureCallback;
    private int _captureCountdown;
    private string _captureWhat = "";
    private bool _suppressSelection;
    private bool _suppressMacroSelection;
    private bool _suppressTypeChange;
    private bool _updatingMacroSettings;
    private bool _recording;

    public MacroWindow(MacroLibrary library, Func<string?> saved)
    {
        InitializeComponent();

        _library = library;
        _saved = saved;

        foreach (var repeat in new[] { UiLanguage.T("einmalig"), "x-mal", "unbegrenzt" })
            MacroRepeatSelect.Items.Add(repeat);

        MacroRepeatSelect.SelectedIndex = 0;

        foreach (var type in Enum.GetValues<MacroStepType>())
            NewStepType.Items.Add(new TypeItem(type));

        NewStepType.SelectedIndex = 0;

        _player.StepStarted += OnPlayerStep;
        _player.Finished += OnPlayerFinished;
        _recorder.StopRequested += OnRecorderStopRequested;

        // Diagnostic switch: lets the macro probe exercise the editor's recorder with synthetic
        // input, which is otherwise ignored so a macro cannot record itself.
        _recorder.IncludeInjected = Environment.GetEnvironmentVariable("G19_RECORD_INJECTED") == "1";
        _recorder.LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "G19Control", "recording.log");

        _recordTimer.Tick += OnRecordTick;
        _captureTimer.Tick += OnCaptureTick;

        RefreshMacroList();
        LoadMacro(_library.Macros.FirstOrDefault());
        Closing += OnClosing;

        SetStatus(UiLanguage.T("Makros liegen in ") + MacroStore.DefaultPath);
    }

    private void SetStatus(string text) => StatusText.Text = text;

    // ---- macro list -------------------------------------------------------------------------

    private void RefreshMacroList()
    {
        _suppressMacroSelection = true;

        try
        {
            MacroList.Items.Clear();

            foreach (var macro in _library.Macros)
                MacroList.Items.Add(new MacroItem(macro));

            MacroList.SelectedIndex = _macro is null ? -1 : _library.Macros.IndexOf(_macro);
        }
        finally
        {
            _suppressMacroSelection = false;
        }
    }

    private void LoadMacro(Macro? macro)
    {
        _macro = macro;
        _selected = null;
        _editorStep = null;

        MacroName.Text = "";
        MacroHotkey.Text = "";
        MacroToggle.IsChecked = false;
        MacroRepeatCount.Text = MacroPlaybackRules.MinRepeatCount.ToString(CultureInfo.InvariantCulture);
        IgnoreCycleWarning.IsChecked = false;

        _updatingMacroSettings = true;

        try
        {
            RefreshNextMacroChoices(macro?.NextMacroId);

            if (macro is null)
            {
                MacroRepeatSelect.SelectedIndex = 0;
                return;
            }

            MacroName.Text = macro.Name;
            MacroHotkey.Text = macro.Hotkey ?? "";
            MacroToggle.IsChecked = macro.Toggle;
            MacroRepeatSelect.SelectedIndex = (int)macro.RepeatMode;
            MacroRepeatCount.Text = macro.RepeatCount.ToString(CultureInfo.InvariantCulture);
            IgnoreCycleWarning.IsChecked = macro.IgnoreCycleWarning;
        }
        finally
        {
            _updatingMacroSettings = false;
            MacroRepeatCount.IsEnabled = MacroRepeatSelect.SelectedIndex == 1;
        }

        MacroStatus.Text = macro is null
            ? UiLanguage.T("noch kein Makro angelegt")
            : UiLanguage.TFormat($"{macro.Steps.Count} Schritte · {DescribePlayback(macro)} · {MacroStore.DefaultPath}");
        RefreshTree();
    }

    private void OnMacroSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressMacroSelection || MacroList.SelectedItem is not MacroItem item)
            return;

        if (!ReferenceEquals(item.Macro, _macro))
            LoadMacro(item.Macro);
    }

    private void OnNewMacro(object sender, RoutedEventArgs e)
    {
        if (_recording)
            FinishRecording();

        _macro = _library.Add();
        Save(UiLanguage.T("Makro angelegt."));
        RefreshMacroList();
        LoadMacro(_macro);

        MacroName.Focus();
        MacroName.SelectAll();
    }

    private void OnDuplicateMacro(object sender, RoutedEventArgs e)
    {
        if (_macro is not { } source)
            return;

        var copy = _library.Add(source.Name + " Kopie");
        copy.Steps = source.Steps.Select(step => step.Clone()).ToList();
        copy.Hotkey = null;
        copy.Toggle = source.Toggle;
        copy.RepeatMode = source.RepeatMode;
        copy.RepeatCount = source.RepeatCount;
        copy.NextMacroId = source.NextMacroId;
        copy.IgnoreCycleWarning = source.IgnoreCycleWarning;

        _macro = copy;
        Save(UiLanguage.T("Makro dupliziert."));
        RefreshMacroList();
        LoadMacro(copy);
    }

    private void OnDeleteMacro(object sender, RoutedEventArgs e)
    {
        if (_macro is not { } macro)
            return;

        if (MessageBox.Show(this,
                string.Format(CultureInfo.CurrentCulture,
                    UiLanguage.T("Makro „{0}“ löschen?"), macro.Name),
                UiLanguage.T("Makro löschen"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _library.Remove(macro.Id);
        _macro = _library.Macros.FirstOrDefault();
        Save(UiLanguage.T("Makro gelöscht."));
        RefreshMacroList();
        LoadMacro(_macro);
    }

    private void OnRenameMacro(object sender, RoutedEventArgs e) => RenameMacro();

    private void OnMacroNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            RenameMacro();
    }

    private void RenameMacro()
    {
        if (_macro is not { } macro)
            return;

        var name = MacroName.Text.Trim();
        if (name.Length == 0)
        {
            MacroName.Text = macro.Name;
            SetStatus(UiLanguage.T("Der Name darf nicht leer sein."));
            return;
        }

        macro.Name = name.Length > 60 ? name[..60] : name;
        Save(UiLanguage.T("Name übernommen."));
        RefreshMacroList();
        SetStatus(UiLanguage.TFormat($"Makro heißt jetzt „{macro.Name}“."));
    }

    private void OnApplyHotkey(object sender, RoutedEventArgs e) => ApplyHotkey();

    private void OnMacroHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            ApplyHotkey();
    }

    private void ApplyHotkey()
    {
        if (_macro is not { } macro)
            return;

        var text = MacroHotkey.Text.Trim();

        if (text.Length == 0)
        {
            macro.Hotkey = null;
            Save(UiLanguage.T("Hotkey entfernt."));
            SetStatus(UiLanguage.T("Hotkey entfernt."));
            return;
        }

        if (!VirtualKeys.TryParse(text, out var chord, out var error))
        {
            SetStatus(UiLanguage.T("Hotkey ungültig: ") + error);
            return;
        }

        if (!chord.HasModifiers)
        {
            SetStatus(UiLanguage.T("Ein globaler Hotkey braucht mindestens Ctrl, Alt, Shift oder Win."));
            return;
        }

        var normalized = VirtualKeys.Describe(chord);
        var clash = _library.Macros.FirstOrDefault(m => !ReferenceEquals(m, macro)
            && string.Equals(m.Hotkey, normalized, StringComparison.OrdinalIgnoreCase));

        if (clash is not null)
        {
            SetStatus(UiLanguage.TFormat($"„{normalized}“ gehört schon zu „{clash.Name}“."));
            return;
        }

        macro.Hotkey = normalized;
        MacroHotkey.Text = normalized;

        var saveError = _saved();
        SetStatus(saveError is null
            ? UiLanguage.TFormat($"Hotkey {normalized} gesetzt.")
            : UiLanguage.T("Nicht gespeichert: ") + saveError);
    }

    private void OnClearHotkey(object sender, RoutedEventArgs e)
    {
        if (_macro is not { } macro)
            return;

        macro.Hotkey = null;
        MacroHotkey.Text = "";
        Save(UiLanguage.T("Hotkey entfernt."));
        SetStatus(UiLanguage.T("Hotkey entfernt."));
    }

    // ---- playback settings -------------------------------------------------------------------

    private void RefreshNextMacroChoices(string? selectedId)
    {
        MacroNext.Items.Clear();
        MacroNext.Items.Add(new ComboBoxItem { Content = UiLanguage.T("(kein)"), Tag = null });

        foreach (var candidate in _library.Macros)
            MacroNext.Items.Add(new ComboBoxItem { Content = candidate.Name, Tag = candidate.Id });

        SelectNextMacro(selectedId);
    }

    private void SelectNextMacro(string? id)
    {
        for (var i = 0; i < MacroNext.Items.Count; i++)
        {
            if (MacroNext.Items[i] is ComboBoxItem item
                && string.Equals(item.Tag as string, id, StringComparison.OrdinalIgnoreCase))
            {
                MacroNext.SelectedIndex = i;
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            MacroNext.SelectedIndex = 0;
            return;
        }

        MacroNext.Items.Add(new ComboBoxItem { Content = id + " (fehlt)", Tag = id });
        MacroNext.SelectedIndex = MacroNext.Items.Count - 1;
    }

    private string? SelectedNextMacroId() => (MacroNext.SelectedItem as ComboBoxItem)?.Tag as string;

    private void OnMacroRepeatSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingMacroSettings)
            return;

        MacroRepeatCount.IsEnabled = MacroRepeatSelect.SelectedIndex == 1;
    }

    private void OnApplyPlayback(object sender, RoutedEventArgs e)
    {
        if (_macro is not { } macro)
        {
            SetStatus(UiLanguage.T("Kein Makro zum Einstellen."));
            return;
        }

        if (MacroRepeatSelect.SelectedIndex < 0
            || !int.TryParse(MacroRepeatCount.Text.Trim(), out var repeatCount)
            || repeatCount < MacroPlaybackRules.MinRepeatCount)
        {
            SetStatus(UiLanguage.T("Wiederholung: bitte eine Zahl ab 1 angeben."));
            return;
        }

        var previousToggle = macro.Toggle;
        var previousMode = macro.RepeatMode;
        var previousCount = macro.RepeatCount;
        var previousNext = macro.NextMacroId;
        var previousIgnore = macro.IgnoreCycleWarning;

        macro.Toggle = MacroToggle.IsChecked == true;
        macro.RepeatMode = (MacroRepeatMode)MacroRepeatSelect.SelectedIndex;
        macro.RepeatCount = MacroPlaybackRules.NormalizeRepeatCount(repeatCount);
        macro.NextMacroId = SelectedNextMacroId();
        macro.IgnoreCycleWarning = IgnoreCycleWarning.IsChecked == true;

        if (_library.TryFindCycle(macro, out var cycle) && !cycle.Any(m => m.IgnoreCycleWarning))
        {
            var answer = MessageBox.Show(this,
                UiLanguage.T(CycleMessage(cycle)
                    + UiLanguage.T("\n\nTrotzdem übernehmen? Die Kette läuft dann im Kreis, bis")
                    + UiLanguage.T(" du sie stoppst (Sicherheitsgrenze: ")
                    + MacroPlaybackRules.MaxChainLinks
                    + UiLanguage.T(" Glieder).")),
                UiLanguage.T("Kreis in der Makrokette"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (answer != MessageBoxResult.Yes)
            {
                macro.Toggle = previousToggle;
                macro.RepeatMode = previousMode;
                macro.RepeatCount = previousCount;
                macro.NextMacroId = previousNext;
                macro.IgnoreCycleWarning = previousIgnore;

                _updatingMacroSettings = true;

                try
                {
                    MacroToggle.IsChecked = previousToggle;
                    MacroRepeatSelect.SelectedIndex = (int)previousMode;
                    MacroRepeatCount.Text = previousCount.ToString(CultureInfo.InvariantCulture);
                    MacroRepeatCount.IsEnabled = previousMode == MacroRepeatMode.Times;
                    SelectNextMacro(previousNext);
                    IgnoreCycleWarning.IsChecked = previousIgnore;
                }
                finally
                {
                    _updatingMacroSettings = false;
                }

                SetStatus(UiLanguage.T("Kreis nicht übernommen."));
                return;
            }

            macro.IgnoreCycleWarning = true;
            IgnoreCycleWarning.IsChecked = true;
        }

        if (Save(UiLanguage.T("Wiedergabe gespeichert.")) is null)
            RefreshMacroList();
    }

    private static string CycleMessage(IReadOnlyList<Macro> cycle) => cycle.Count == 0
        ? UiLanguage.T("Kreis erkannt.")
        : UiLanguage.T("Kreis erkannt: ") + string.Join(" → ", cycle.Select(m => m.Name)) + " → " + cycle[0].Name + ".";

    private static string DescribeRepeat(MacroRepeatMode mode, int count) => mode switch
    {
        MacroRepeatMode.Once => "1×",
        MacroRepeatMode.Times => count.ToString(CultureInfo.InvariantCulture) + "×",
        MacroRepeatMode.Unlimited => "∞",
        _ => UiLanguage.T("einmalig"),
    };

    private static string DescribePlayback(Macro macro) =>
        (macro.Toggle ? "Toggle" : "Neustart")
        + " · " + DescribeRepeat(macro.RepeatMode, macro.RepeatCount)
        + (string.IsNullOrWhiteSpace(macro.NextMacroId) ? "" : " → " + macro.NextMacroId);

    // ---- step tree --------------------------------------------------------------------------

    private void RefreshTree(MacroStep? selectStep = null, List<MacroStep>? selectBranch = null)
    {
        if (selectStep is null && _selected is not null)
        {
            selectStep = _selected.Step;
            selectBranch = _selected.Branch;
        }

        _nodes.Clear();

        if (_macro is not null)
            CollectNodes(_macro.Steps, depth: 0, prefix: "", _nodes);

        _suppressSelection = true;

        try
        {
            StepList.ItemsSource = null;
            StepList.ItemsSource = _nodes;

            var index = selectStep is null
                ? -1
                : _nodes.FindIndex(n => ReferenceEquals(n.Step, selectStep)
                    && ReferenceEquals(n.Branch, selectBranch));

            if (index < 0 && _nodes.Count > 0)
                index = 0;

            StepList.SelectedIndex = index;
        }
        finally
        {
            _suppressSelection = false;
        }

        _selected = StepList.SelectedItem as StepNode;
        BuildEditor();
    }

    private void CollectNodes(List<MacroStep> steps, int depth, string prefix, List<StepNode> nodes)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var number = prefix.Length == 0 ? $"{i + 1}." : $"{prefix}{i + 1}";

            nodes.Add(new StepNode
            {
                Text = UiLanguage.TFormat($"{number}  {step.Describe()}"),
                Brush = depth == 0 ? LeafBrush : NestedBrush,
                Indent = new Thickness(depth * 18, 0, 0, 0),
                Step = step,
                Owner = steps,
                Index = i,
            });

            if (step.Type != MacroStepType.IfColor)
                continue;

            nodes.Add(new StepNode
            {
                Text = UiLanguage.TFormat($"{number}.D  ▸ Dann ({step.Then.Count})"),
                Brush = HeaderBrush,
                Indent = new Thickness((depth + 1) * 18, 0, 0, 0),
                Step = step,
                Parent = step,
                Branch = step.Then,
                Owner = step.Then,
                Index = -1,
            });

            CollectNodes(step.Then, depth + 2, number + ".D", nodes);

            nodes.Add(new StepNode
            {
                Text = $"{number}.E  ▸ Sonst ({step.Else.Count})",
                Brush = HeaderBrush,
                Indent = new Thickness((depth + 1) * 18, 0, 0, 0),
                Step = step,
                Parent = step,
                Branch = step.Else,
                Owner = step.Else,
                Index = -1,
            });

            CollectNodes(step.Else, depth + 2, number + ".E", nodes);
        }
    }

    private void OnStepSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
            return;

        _selected = StepList.SelectedItem as StepNode;
        BuildEditor();
    }

    private void OnAddStep(object sender, RoutedEventArgs e)
    {
        if (_macro is null)
        {
            SetStatus(UiLanguage.T("Erst ein Makro anlegen (links „Neu“)."));
            return;
        }

        var type = (NewStepType.SelectedItem as TypeItem)?.Type ?? MacroStepType.Delay;
        var step = CreateStep(type);

        switch (_selected)
        {
            case { IsBranch: true } header:
                header.Branch!.Add(step);
                break;
            case { Owner: not null, Index: >= 0 } leaf:
                leaf.Owner.Insert(leaf.Index + 1, step);
                break;
            default:
                _macro.Steps.Add(step);
                break;
        }

        Save(UiLanguage.T("Schritt hinzugefügt."));
        RefreshTree(step, null);
        RefreshMacroList();
        SetStatus(UiLanguage.TFormat($"{TypeName(type)} hinzugefügt – Werte rechts eintragen und „Übernehmen“ drücken."));
    }

    private void OnMoveUp(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnMoveDown(object sender, RoutedEventArgs e) => MoveSelected(+1);

    private void MoveSelected(int delta)
    {
        if (_selected is not { Owner: { } owner, Index: >= 0 } node)
        {
            SetStatus(UiLanguage.T("Zum Verschieben einen Schritt auswählen."));
            return;
        }

        var target = node.Index + delta;

        if (target < 0 || target >= owner.Count)
            return;

        (owner[node.Index], owner[target]) = (owner[target], owner[node.Index]);

        Save(UiLanguage.T("Reihenfolge geändert."));
        RefreshTree(node.Step, null);
        RefreshMacroList();
    }

    private void OnDuplicateStep(object sender, RoutedEventArgs e)
    {
        if (_selected is not { Owner: { } owner, Index: >= 0 } node)
        {
            SetStatus(UiLanguage.T("Zum Duplizieren einen Schritt auswählen."));
            return;
        }

        var copy = node.Step!.Clone();
        owner.Insert(node.Index + 1, copy);

        Save(UiLanguage.T("Schritt dupliziert."));
        RefreshTree(copy, null);
        RefreshMacroList();
    }

    private void OnDeleteStep(object sender, RoutedEventArgs e) => DeleteSelectedStep();

    private void DeleteSelectedStep()
    {
        if (_selected is not { } node)
            return;

        if (node.IsBranch)
        {
            if (node.Branch!.Count == 0)
                return;

            if (MessageBox.Show(this,
                    string.Format(CultureInfo.CurrentCulture,
                        UiLanguage.T("Alle {0} Schritte in diesem Zweig löschen?"), node.Branch.Count),
                    UiLanguage.T("Zweig leeren"), MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            node.Branch.Clear();
            Save(UiLanguage.T("Zweig geleert."));
            RefreshTree(node.Step, node.Branch);
            RefreshMacroList();
            return;
        }

        if (node.Owner is not { } owner || node.Index < 0)
            return;

        owner.RemoveAt(node.Index);

        MacroStep? next = owner.Count == 0
            ? null
            : owner[Math.Min(node.Index, owner.Count - 1)];

        List<MacroStep>? nextBranch = null;

        if (next is null)
        {
            // The list is now empty: fall back to the "Dann"/"Sonst" row that owns it.
            var header = _nodes.FirstOrDefault(n => n.IsBranch && ReferenceEquals(n.Branch, owner));
            if (header is not null)
            {
                next = header.Step;
                nextBranch = header.Branch;
            }
        }

        Save(UiLanguage.T("Schritt gelöscht."));
        RefreshTree(next ?? _selected?.Parent, nextBranch);
        RefreshMacroList();
    }

    // ---- step editor ------------------------------------------------------------------------

    private void BuildEditor()
    {
        EditorPanel.Children.Clear();
        _appliers.Clear();
        _editorStep = null;
        _suppressTypeChange = true;

        try
        {
            if (_selected?.Step is not { } step)
            {
                EditorPanel.Children.Add(Hint(UiLanguage.T("Noch kein Makro oder Schritt ausgewählt. ")
                    + UiLanguage.T("Links ein Makro wählen, dann „＋ Schritt“ drücken.")));
                return;
            }

            _editorStep = step;

            var typeRow = Row("Typ");
            var typeCombo = new ComboBox { Width = 230 };

            foreach (var type in Enum.GetValues<MacroStepType>())
                typeCombo.Items.Add(new TypeItem(type));

            typeCombo.SelectedItem = typeCombo.Items.Cast<TypeItem>().First(t => t.Type == step.Type);
            typeCombo.IsEnabled = !_selected.IsBranch;
            typeRow.Children.Add(typeCombo);
            typeCombo.SelectionChanged += OnTypeChanged;

            if (_selected.IsBranch)
            {
                EditorPanel.Children.Add(Hint(UiLanguage.TFormat($"Dies ist der Zweig „{(_selected.Branch == step.Then ? "Dann" : "Sonst")}“. ")
                    + UiLanguage.T("„＋ Schritt“ fügt hier ein; die Farbbedingung steht oben im Schritt selbst.")));
            }

            switch (step.Type)
            {
                case MacroStepType.Key:
                    BuildKeyEditor(step, showHold: true);
                    break;
                case MacroStepType.KeyDown:
                case MacroStepType.KeyUp:
                    BuildKeyEditor(step, showHold: false);
                    break;
                case MacroStepType.MouseMove:
                    BuildMouseMoveEditor(step);
                    break;
                case MacroStepType.MouseButton:
                    BuildMouseButtonEditor(step);
                    break;
                case MacroStepType.MouseButtonDown:
                case MacroStepType.MouseButtonUp:
                    BuildMouseButtonEditor(step, release: step.Type == MacroStepType.MouseButtonUp);
                    break;
                case MacroStepType.MouseWheel:
                    BuildMouseWheelEditor(step);
                    break;
                case MacroStepType.Delay:
                    BuildDelayEditor(step);
                    break;
                case MacroStepType.Launch:
                    BuildLaunchEditor(step);
                    break;
                case MacroStepType.WaitWindow:
                    BuildWaitWindowEditor(step);
                    break;
                case MacroStepType.WaitColor:
                case MacroStepType.IfColor:
                    BuildColorEditor(step);
                    break;
                case MacroStepType.Comment:
                    BuildCommentEditor(step);
                    break;
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var apply = new Button { Content = UiLanguage.T("Übernehmen"), MinWidth = 110 };
            apply.Click += (_, _) => ApplyEditor();
            buttons.Children.Add(apply);

            var revert = new Button { Content = UiLanguage.T("Verwerfen") };
            revert.Click += (_, _) => BuildEditor();
            buttons.Children.Add(revert);

            var delete = new Button { Content = UiLanguage.T("Schritt löschen") };
            delete.Click += (_, _) => DeleteSelectedStep();
            buttons.Children.Add(delete);

            EditorPanel.Children.Add(buttons);
        }
        finally
        {
            _suppressTypeChange = false;
        }
    }

    private void OnTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressTypeChange || _editorStep is null || sender is not ComboBox combo)
            return;

        if (combo.SelectedItem is not TypeItem item || item.Type == _editorStep.Type)
            return;

        _editorStep.Type = item.Type;

        var saveError = _saved();
        RefreshTree(_editorStep, null);
        RefreshMacroList();

        SetStatus(saveError is null
            ? UiLanguage.TFormat($"Typ auf „{TypeName(item.Type)}“ geändert.")
            : UiLanguage.T("Nicht gespeichert: ") + saveError);
    }

    private void ApplyEditor()
    {
        if (_editorStep is not { } step)
            return;

        var copy = step.Clone();

        foreach (var apply in _appliers)
        {
            if (!apply(copy))
                return;
        }

        CopyStep(copy, step);

        var saveError = _saved();
        RefreshTree(step, _selected?.Branch);
        RefreshMacroList();

        SetStatus(saveError is null ? UiLanguage.T("Schritt übernommen.") : UiLanguage.T("Nicht gespeichert: ") + saveError);
    }

    /// <summary>Copies every value except the branch lists, which are edited through the step list.</summary>
    private static void CopyStep(MacroStep from, MacroStep to)
    {
        to.Type = from.Type;
        to.Keys = from.Keys;
        to.HoldMs = from.HoldMs;
        to.X = from.X;
        to.Y = from.Y;
        to.Width = from.Width;
        to.Height = from.Height;
        to.Color = from.Color;
        to.Tolerance = from.Tolerance;
        to.TimeoutMs = from.TimeoutMs;
        to.DelayMs = from.DelayMs;
        to.Inverted = from.Inverted;
        to.WheelDelta = from.WheelDelta;
        to.Button = from.Button;
        to.Target = from.Target;
        to.Arguments = from.Arguments;
        to.Match = from.Match;
    }

    private void BuildKeyEditor(MacroStep step, bool showHold)
    {
        var row = Row(UiLanguage.T("Tasten"));
        var box = Box(row, step.Keys ?? "", 240);

        var capture = new CheckBox
        {
            Content = UiLanguage.T("aufnehmen"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = UiLanguage.T("Einschalten, dann die gewünschte Kombination drücken."),
        };

        row.Children.Add(capture);

        box.PreviewKeyDown += (_, e) =>
        {
            if (capture.IsChecked != true)
                return;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
                return;

            var virtualKey = KeyInterop.VirtualKeyFromKey(key);
            if (virtualKey == 0)
                return;

            var modifiers = Keyboard.Modifiers;
            var chord = new KeyChord(
                (ushort)virtualKey,
                modifiers.HasFlag(ModifierKeys.Control),
                modifiers.HasFlag(ModifierKeys.Shift),
                modifiers.HasFlag(ModifierKeys.Alt),
                modifiers.HasFlag(ModifierKeys.Windows));

            box.Text = VirtualKeys.Describe(chord);
            e.Handled = true;
        };

        EditorPanel.Children.Add(Hint(UiLanguage.T("Z. B. „Ctrl+Alt+F5“, „A“ oder „Strg+Umschalt+Pos1“. ")
            + UiLanguage.T("Die Taste gilt für die aktuelle Tastaturbelegung.")
            + (showHold ? "" : UiLanguage.T(" Bei getrennten Ereignissen steht die Haltezeit in einer Pause zwischen ↓ und ↑."))));

        TextBox? holdBox = null;
        if (showHold)
        {
            var hold = Row("Halten");
            holdBox = Number(hold, step.HoldMs, 70);
            hold.Children.Add(Unit(UiLanguage.T("ms · 0 = so kurz wie möglich")));
        }

        _appliers.Add(s =>
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                SetStatus(UiLanguage.T("Bitte eine Taste angeben."));
                return false;
            }

            if (!VirtualKeys.TryParse(box.Text, out _, out var error))
            {
                SetStatus(UiLanguage.T("Taste ungültig: ") + error);
                return false;
            }

            var holdMs = 0;
            if (holdBox is not null && !TryRead(holdBox, "Halten", 0, 60_000, out holdMs))
                return false;

            s.Keys = box.Text.Trim();
            s.HoldMs = holdMs;
            return true;
        });
    }

    private void BuildMouseMoveEditor(MacroStep step)
    {
        var row = Row("Ziel");
        var xBox = Number(row, step.X, 70);
        row.Children.Add(Label("X"));
        var yBox = Number(row, step.Y, 70);
        row.Children.Add(Label("Y"));

        var capture = new Button { Content = UiLanguage.T("3 s → Position aufnehmen"), Margin = new Thickness(6, 0, 0, 0) };
        row.Children.Add(capture);

        capture.Click += (_, _) => BeginCapture(UiLanguage.T("Position"), (x, y) =>
        {
            xBox.Text = x.ToString(CultureInfo.InvariantCulture);
            yBox.Text = y.ToString(CultureInfo.InvariantCulture);
            SetStatus(UiLanguage.TFormat($"Position {x},{y} übernommen – noch „Übernehmen“ drücken."));
        });

        EditorPanel.Children.Add(Hint(UiLanguage.T("Absolute Bildschirmkoordinaten (alle Monitore zusammen). ")
            + UiLanguage.T("Aufnahme: Knopf drücken, Maus zum Ziel bewegen, 3 Sekunden warten.")));

        _appliers.Add(s =>
        {
            if (!TryRead(xBox, "X", -100_000, 100_000, out var x)
                || !TryRead(yBox, "Y", -100_000, 100_000, out var y))
                return false;

            s.X = x;
            s.Y = y;
            return true;
        });
    }

    private void BuildMouseButtonEditor(MacroStep step, bool release = false)
    {
        var row = Row(UiLanguage.T("Taste"));
        var combo = new ComboBox { Width = 160 };
        combo.Items.Add(new ButtonItem(MouseButtonKind.Left, "Links"));
        combo.Items.Add(new ButtonItem(MouseButtonKind.Right, "Rechts"));
        combo.Items.Add(new ButtonItem(MouseButtonKind.Middle, UiLanguage.T("Mitte")));
        combo.SelectedItem = combo.Items.Cast<ButtonItem>().First(b => b.Button == step.Button);
        row.Children.Add(combo);

        EditorPanel.Children.Add(Hint(release
            ? UiLanguage.T("Lässt die gewählte Maustaste wieder los. Die Haltezeit steht in einer Pause zwischen")
              + UiLanguage.T(" „Maustaste drücken“ und diesem Schritt.")
            : UiLanguage.T("Drückt die gewählte Maustaste an der aktuellen Position. Vorher einen")
              + UiLanguage.T(" „Maus bewegen“-Schritt einfügen, wenn die Position wichtig ist.")
              + UiLanguage.T(" Die Haltezeit steht in einer Pause vor dem Loslassen.")));

        _appliers.Add(s =>
        {
            if (combo.SelectedItem is ButtonItem item)
                s.Button = item.Button;

            return true;
        });
    }

    private void BuildMouseWheelEditor(MacroStep step)
    {
        var row = Row("Richtung");
        var combo = new ComboBox { Width = 120 };
        combo.Items.Add(UiLanguage.T("nach oben"));
        combo.Items.Add(UiLanguage.T("nach unten"));
        combo.SelectedIndex = step.WheelDelta >= 0 ? 0 : 1;
        row.Children.Add(combo);

        row.Children.Add(Label("Rasten"));
        var notchesBox = Number(row, Math.Max(1, Math.Abs(step.WheelDelta) / 120), 60);

        _appliers.Add(s =>
        {
            if (!TryRead(notchesBox, "Rasten", 1, 100, out var notches))
                return false;

            s.WheelDelta = combo.SelectedIndex == 1 ? -notches * 120 : notches * 120;
            return true;
        });
    }

    private void BuildDelayEditor(MacroStep step)
    {
        var row = Row(UiLanguage.T("Dauer"));
        var box = Number(row, step.DelayMs, 80);
        row.Children.Add(Unit("ms"));

        _appliers.Add(s =>
        {
            if (!TryRead(box, UiLanguage.T("Dauer"), 0, 3_600_000, out var delay))
                return false;

            s.DelayMs = delay;
            return true;
        });
    }

    private void BuildLaunchEditor(MacroStep step)
    {
        var pathRow = Row(UiLanguage.T("Programm"));
        var pathBox = Box(pathRow, step.Target ?? "", 320);

        var browse = new Button { Content = "…", MinWidth = 32, Margin = new Thickness(0, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog
            {
                Filter = UiLanguage.T("Programme (*.exe)|*.exe|Alle Dateien (*.*)|*.*"),
                CheckFileExists = true,
            };

            if (dialog.ShowDialog(this) == true)
                pathBox.Text = dialog.FileName;
        };

        pathRow.Children.Add(browse);

        var argumentsRow = Row("Argumente");
        var argumentsBox = Box(argumentsRow, step.Arguments ?? "", 320);

        EditorPanel.Children.Add(Hint(UiLanguage.T("Startet über die Shell, also auch Dokumente und URLs. ")
            + UiLanguage.T("Leerzeichen im Pfad sind kein Problem.")));

        _appliers.Add(s =>
        {
            if (string.IsNullOrWhiteSpace(pathBox.Text))
            {
                SetStatus(UiLanguage.T("Bitte ein Programm angeben."));
                return false;
            }

            s.Target = pathBox.Text.Trim();
            s.Arguments = string.IsNullOrWhiteSpace(argumentsBox.Text) ? null : argumentsBox.Text.Trim();
            return true;
        });
    }

    private void BuildWaitWindowEditor(MacroStep step)
    {
        var matchRow = Row(UiLanguage.T("Fenster"));
        var matchBox = Box(matchRow, step.Match ?? "", 260);
        EditorPanel.Children.Add(Hint(UiLanguage.T("Teil des Fenstertitels oder Prozessname, Groß-/Kleinschreibung egal.")));

        var timeoutRow = Row("Timeout");
        var timeoutBox = Number(timeoutRow, step.TimeoutMs, 80);
        timeoutRow.Children.Add(Unit(UiLanguage.T("ms · 0 = unbegrenzt")));

        _appliers.Add(s =>
        {
            if (string.IsNullOrWhiteSpace(matchBox.Text))
            {
                SetStatus(UiLanguage.T("Bitte einen Fenstertitel oder Prozessnamen angeben."));
                return false;
            }

            if (!TryRead(timeoutBox, "Timeout", 0, 3_600_000, out var timeout))
                return false;

            s.Match = matchBox.Text.Trim();
            s.TimeoutMs = timeout;
            return true;
        });
    }

    private void BuildColorEditor(MacroStep step)
    {
        var colorRow = Row(UiLanguage.T("Farbe"));
        var colorBox = Box(colorRow, step.Color ?? "FF00FF", 100);
        colorRow.Children.Add(Label("±"));
        var toleranceBox = Number(colorRow, step.Tolerance, 56);

        var pick = new Button { Content = UiLanguage.T("3 s → aufnehmen"), Margin = new Thickness(6, 0, 0, 0) };
        colorRow.Children.Add(pick);

        var areaRow = Row("Bereich");
        var xBox = Number(areaRow, step.X, 64);
        areaRow.Children.Add(Label("X"));
        var yBox = Number(areaRow, step.Y, 64);
        areaRow.Children.Add(Label("Y"));
        var widthBox = Number(areaRow, Math.Max(1, step.Width), 56);
        areaRow.Children.Add(Label("B ×"));
        var heightBox = Number(areaRow, Math.Max(1, step.Height), 56);

        pick.Click += (_, _) => BeginCapture(UiLanguage.T("Farbe"), (x, y) =>
        {
            xBox.Text = x.ToString(CultureInfo.InvariantCulture);
            yBox.Text = y.ToString(CultureInfo.InvariantCulture);
            widthBox.Text = "1";
            heightBox.Text = "1";

            if (!ScreenSampler.TryGetAverageColor(x, y, 1, 1, out var color))
            {
                SetStatus(UiLanguage.T("Farbe konnte nicht gelesen werden."));
                return;
            }

            colorBox.Text = $"{color.R:X2}{color.G:X2}{color.B:X2}";
            SetStatus(UiLanguage.TFormat($"Farbe {color} bei {x},{y} aufgenommen – noch „Übernehmen“ drücken."));
        });

        EditorPanel.Children.Add(Hint(UiLanguage.T("Region: Breite/Höhe 1 = ein Pixel, größer = Durchschnitt. ")
            + UiLanguage.T("Toleranz = erlaubte Abweichung pro Farbkanal (0–255).")));

        var timeoutRow = Row("Timeout");
        var timeoutBox = Number(timeoutRow, step.TimeoutMs, 80);
        timeoutRow.Children.Add(Unit(UiLanguage.T("ms · 0 = unbegrenzt")));

        var invertedRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var invertedBox = new CheckBox
        {
            Content = step.Type == MacroStepType.IfColor
                ? UiLanguage.T("Zweig, wenn die Farbe NICHT da ist")
                : UiLanguage.T("warten, bis die Farbe weg ist"),
            IsChecked = step.Inverted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        invertedRow.Children.Add(invertedBox);
        EditorPanel.Children.Add(invertedRow);

        if (step.Type == MacroStepType.IfColor)
        {
            EditorPanel.Children.Add(Hint(UiLanguage.TFormat($"Verzweigung: Dann {step.Then.Count} Schritte, ")
                + UiLanguage.TFormat($"Sonst {step.Else.Count} Schritte. Beide Zweige stehen als aufklappbare ")
                + UiLanguage.T("Zeilen in der Liste; dort auswählen und „＋ Schritt“ drücken.")));
        }

        _appliers.Add(s =>
        {
            var hex = colorBox.Text.Trim().TrimStart('#');

            if (!Rgb8.TryParseHex(hex, out var color))
            {
                SetStatus(UiLanguage.T("Farbe als RRGGBB angeben, z. B. FF00FF."));
                return false;
            }

            if (!TryRead(toleranceBox, "Toleranz", 0, 255, out var tolerance)
                || !TryRead(xBox, "X", -100_000, 100_000, out var x)
                || !TryRead(yBox, "Y", -100_000, 100_000, out var y)
                || !TryRead(widthBox, UiLanguage.T("Breite"), 1, 10_000, out var width)
                || !TryRead(heightBox, UiLanguage.T("Höhe"), 1, 10_000, out var height)
                || !TryRead(timeoutBox, "Timeout", 0, 3_600_000, out var timeout))
                return false;

            s.Color = hex.ToUpperInvariant();
            s.Tolerance = tolerance;
            s.X = x;
            s.Y = y;
            s.Width = width;
            s.Height = height;
            s.TimeoutMs = timeout;
            s.Inverted = invertedBox.IsChecked == true;
            return true;
        });
    }

    private void BuildCommentEditor(MacroStep step)
    {
        var row = Row("Notiz");
        var box = Box(row, step.Keys ?? "", 400);
        _appliers.Add(s =>
        {
            s.Keys = box.Text.Trim();
            return true;
        });
    }

    // ---- recording and playback -------------------------------------------------------------

    private void OnRecord(object sender, RoutedEventArgs e)
    {
        if (_recording)
        {
            FinishRecording();
            return;
        }

        if (!_recorder.Start())
        {
            SetStatus(UiLanguage.T("Aufnahme startet nicht: ") + _recorder.LastError);
            return;
        }

        // Clicks inside the editor (the stop button, list, fields) must not become macro steps.
        _recorder.IgnoreMouseArea = EditorScreenRect();

        _recording = true;
        RecordButton.Content = UiLanguage.T("■ Aufnahme stoppen (F9)");
        RecordButton.Background = new SolidColorBrush(Color.FromRgb(0x7A, 0x1F, 0x2A));
        _recordTimer.Start();
        SetStatus(UiLanguage.T("Aufnahme läuft. Tippen/klicken; F9 oder der Knopf beendet sie."));
    }

    private void FinishRecording()
    {
        if (!_recording)
            return;

        _recordTimer.Stop();
        _recording = false;
        RecordButton.Content = UiLanguage.T("● Aufnehmen");
        RecordButton.ClearValue(BackgroundProperty);

        _recorder.IgnoreMouseArea = null;
        var raw = _recorder.RawEventCount;
        var recorded = _recorder.Stop(UiLanguage.T("Aufnahme ") + DateTime.Now.ToString("HH:mm:ss"));

        if (recorded.Steps.Count == 0)
        {
            SetStatus(raw == 0
                ? UiLanguage.T("Nichts aufgenommen: es kam keine einzige Eingabe an. Der Tastatur-Hook wird ")
                    + UiLanguage.T("vermutlich von einem anderen Programm blockiert.")
                : UiLanguage.TFormat($"Nichts aufgenommen: {raw} Eingaben kamen an, aber keine wurde ein Schritt. ")
                    + UiLanguage.T("Nur Modifikatortasten (z. B. „Win“ allein) und Klicks im Editor ergeben keinen ")
                    + UiLanguage.T("Schritt. Nimm eine normale Buchstabentaste oder einen Mausklick auf."));
            return;
        }

        if (_macro is { Steps.Count: 0 })
        {
            _macro.Steps.AddRange(recorded.Steps);
        }
        else
        {
            _macro = _library.Add(recorded.Name);
            _macro.Steps = recorded.Steps;
        }

        Save(UiLanguage.T("Aufnahme übernommen."));
        RefreshMacroList();
        LoadMacro(_macro);
        SetStatus(UiLanguage.TFormat($"Aufnahme fertig: {_macro?.Steps.Count ?? recorded.Steps.Count} Schritte. ")
            + UiLanguage.T("Oben in der Liste prüfen und bei Bedarf kürzen."));
    }

    private void OnRecorderStopRequested() => Dispatcher.InvokeAsync(FinishRecording);

    private void OnRecordTick(object? sender, EventArgs e)
    {
        if (!_recording)
            return;

        SetStatus(UiLanguage.TFormat($"Aufnahme läuft · {_recorder.RawEventCount} Eingaben")
            + (_recorder.LastEvent is { } last ? UiLanguage.TFormat($" (zuletzt: {last})") : "")
            + UiLanguage.T(" · F9 beendet sie."));
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (_recording)
            FinishRecording();

        if (_macro is not { } macro)
        {
            SetStatus(UiLanguage.T("Kein Makro zum Abspielen."));
            return;
        }

        if (!_player.Trigger(macro, _library, out var message))
        {
            SetStatus(message ?? UiLanguage.T("Makro konnte nicht gestartet werden."));
            return;
        }

        if (message?.Contains(UiLanguage.T("gestoppt"), StringComparison.OrdinalIgnoreCase) == true)
        {
            SetStatus(message);
            return;
        }

        PlayButton.IsEnabled = false;
        SetStatus(message ?? UiLanguage.TFormat($"spielt „{macro.Name}“ … („Stop“ beendet)"));
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        if (_recording)
        {
            FinishRecording();
            return;
        }

        _player.Stop();
        SetStatus(UiLanguage.T("gestoppt."));
    }

    private void OnPlayerStep(MacroStep step) => Dispatcher.InvokeAsync(() =>
    {
        var index = _nodes.FindIndex(n => ReferenceEquals(n.Step, step) && n.Branch is null);

        if (index < 0)
            return;

        _suppressSelection = true;

        try
        {
            StepList.SelectedIndex = index;
            StepList.ScrollIntoView(_nodes[index]);
        }
        finally
        {
            _suppressSelection = false;
        }
    });

    private void OnPlayerFinished(Exception? error) => Dispatcher.InvokeAsync(() =>
    {
        PlayButton.IsEnabled = true;
        SetStatus(error is null ? "fertig." : UiLanguage.T("Fehler: ") + error.Message);
    });

    // ---- screen capturing helpers -----------------------------------------------------------

    private void BeginCapture(string what, Action<int, int> callback)
    {
        _captureCallback = callback;
        _captureWhat = what;
        _captureCountdown = 3;
        _captureTimer.Start();
        SetStatus(UiLanguage.TFormat($"{what}: Maus auf die Zielstelle bewegen – {_captureCountdown} …"));
    }

    private void OnCaptureTick(object? sender, EventArgs e)
    {
        _captureCountdown--;

        if (_captureCountdown > 0)
        {
            SetStatus(UiLanguage.TFormat($"{_captureWhat}: Maus auf die Zielstelle bewegen – {_captureCountdown} …"));
            return;
        }

        _captureTimer.Stop();

        var callback = _captureCallback;
        _captureCallback = null;

        if (callback is null)
            return;

        _ = GetCursorPos(out var point);
        callback(point.X, point.Y);
    }

    // ---- small UI helpers -------------------------------------------------------------------

    /// <summary>
    /// The editor window in physical screen pixels. Mouse events inside it are ignored while
    /// recording, so clicking "stop" does not end up as the last step of the macro.
    /// </summary>
    private System.Drawing.Rectangle EditorScreenRect()
    {
        var topLeft = PointToScreen(new System.Windows.Point(0, 0));
        var bottomRight = PointToScreen(new System.Windows.Point(ActualWidth, ActualHeight));

        var rect = System.Drawing.Rectangle.FromLTRB(
            (int)Math.Round(topLeft.X),
            (int)Math.Round(topLeft.Y),
            (int)Math.Round(bottomRight.X),
            (int)Math.Round(bottomRight.Y));

        rect.Inflate(2, 2);
        return rect;
    }

    private StackPanel Row(string label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(new TextBlock
        {
            Text = label,
            Width = 110,
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
        });

        EditorPanel.Children.Add(row);
        return row;
    }

    private static TextBox Box(StackPanel row, string value, double width)
    {
        var box = new TextBox { Text = value, Width = width, Margin = new Thickness(0, 0, 6, 0) };
        row.Children.Add(box);
        return box;
    }

    private static TextBox Number(StackPanel row, int value, double width) =>
        Box(row, value.ToString(CultureInfo.InvariantCulture), width);

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = MutedBrush,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 6, 0),
    };

    private static TextBlock Unit(string text) => new()
    {
        Text = text,
        Foreground = DimBrush,
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 11,
        Margin = new Thickness(0, 0, 8, 0),
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Foreground = DimBrush,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 11,
        Margin = new Thickness(0, 0, 0, 8),
    };

    private bool TryRead(TextBox box, string name, int min, int max, out int value)
    {
        if (!int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            SetStatus(UiLanguage.TFormat($"„{name}“ ist keine ganze Zahl."));
            return false;
        }

        if (value < min || value > max)
        {
            SetStatus(UiLanguage.TFormat($"„{name}“ muss zwischen {min} und {max} liegen."));
            return false;
        }

        return true;
    }

    private string? Save(string status)
    {
        var error = _saved();
        SetStatus(error is null ? status + UiLanguage.T(" Gespeichert.") : UiLanguage.T("Nicht gespeichert: ") + error);
        RefreshMacroStatus();
        return error;
    }

    private void RefreshMacroStatus()
    {
        if (_macro is not { } macro)
            return;

        MacroStatus.Text = UiLanguage.TFormat($"{macro.Steps.Count} Schritte · {DescribePlayback(macro)}")
            + (string.IsNullOrWhiteSpace(macro.Hotkey) ? "" : UiLanguage.TFormat($" · Hotkey {macro.Hotkey}"))
            + $" · {MacroStore.DefaultPath}";
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_recording)
            FinishRecording();

        _captureTimer.Stop();
        _recordTimer.Stop();
        _player.Dispose();
        _recorder.Dispose();
    }

    // ---- nested types -----------------------------------------------------------------------

    private sealed class MacroItem(Macro macro)
    {
        public Macro Macro { get; } = macro;

        public override string ToString()
        {
            var hotkey = string.IsNullOrWhiteSpace(Macro.Hotkey) ? "" : UiLanguage.TFormat($"  ·  {Macro.Hotkey}");
            return UiLanguage.TFormat($"{Macro.Name}  ·  {Macro.Steps.Count} Schritte")
                + UiLanguage.TFormat($"  ·  {DescribePlayback(Macro)}{hotkey}");
        }
    }

    private sealed record TypeItem(MacroStepType Type)
    {
        public override string ToString() => TypeName(Type);
    }

    private sealed record ButtonItem(MouseButtonKind Button, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed class StepNode
    {
        public string Text { get; init; } = "";

        public Brush Brush { get; init; } = LeafBrush;

        public Thickness Indent { get; init; }

        public MacroStep? Step { get; init; }

        public MacroStep? Parent { get; init; }

        /// <summary>Set for the "Dann"/"Sonst" rows; points at the list that row stands for.</summary>
        public List<MacroStep>? Branch { get; init; }

        /// <summary>List the step lives in, used for insert/move/delete.</summary>
        public List<MacroStep>? Owner { get; init; }

        public int Index { get; init; }

        public bool IsBranch => Branch is not null;

        public override string ToString() => Text;
    }

    private static string TypeName(MacroStepType type) => type switch
    {
        MacroStepType.Key => UiLanguage.T("Taste"),
        MacroStepType.MouseMove => UiLanguage.T("Maus bewegen"),
        MacroStepType.MouseButton => UiLanguage.T("Mausklick"),
        MacroStepType.MouseWheel => UiLanguage.T("Mausrad"),
        MacroStepType.Delay => UiLanguage.T("Pause"),
        MacroStepType.Launch => UiLanguage.T("Programm starten"),
        MacroStepType.WaitWindow => UiLanguage.T("Warte auf Fenster"),
        MacroStepType.WaitColor => UiLanguage.T("Warte auf Farbe"),
        MacroStepType.IfColor => UiLanguage.T("Wenn Farbe (Verzweigung)"),
        MacroStepType.Comment => "Notiz",
        MacroStepType.KeyDown => UiLanguage.T("Taste drücken"),
        MacroStepType.KeyUp => UiLanguage.T("Taste loslassen"),
        MacroStepType.MouseButtonDown => UiLanguage.T("Maustaste drücken"),
        MacroStepType.MouseButtonUp => UiLanguage.T("Maustaste loslassen"),
        _ => type.ToString(),
    };

    private static MacroStep CreateStep(MacroStepType type)
    {
        _ = GetCursorPos(out var cursor);
        var step = new MacroStep { Type = type };

        switch (type)
        {
            case MacroStepType.Key:
                step.Keys = "A";
                break;
            case MacroStepType.MouseMove:
                step.X = cursor.X;
                step.Y = cursor.Y;
                break;
            case MacroStepType.MouseButton:
                step.Button = MouseButtonKind.Left;
                break;
            case MacroStepType.MouseWheel:
                step.WheelDelta = 120;
                break;
            case MacroStepType.Delay:
                step.DelayMs = 500;
                break;
            case MacroStepType.Launch:
                step.Target = "";
                break;
            case MacroStepType.WaitWindow:
                step.Match = "";
                step.TimeoutMs = 10_000;
                break;
            case MacroStepType.WaitColor:
            case MacroStepType.IfColor:
                step.Color = "FF00FF";
                step.X = cursor.X;
                step.Y = cursor.Y;
                step.Width = 1;
                step.Height = 1;
                step.Tolerance = 10;
                step.TimeoutMs = 5_000;
                break;
            case MacroStepType.Comment:
                step.Keys = "Notiz";
                break;
            case MacroStepType.KeyDown:
            case MacroStepType.KeyUp:
                step.Keys = "A";
                break;
            case MacroStepType.MouseButtonDown:
            case MacroStepType.MouseButtonUp:
                step.Button = MouseButtonKind.Left;
                break;
        }

        return step;
    }

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);
}
