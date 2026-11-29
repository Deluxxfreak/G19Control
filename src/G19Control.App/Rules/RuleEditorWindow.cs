using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using G19Control.Core.StateEngine;
using G19Control.App.Localization;

namespace G19Control.App.Rules;

/// <summary>
/// Visual editor for the central engine. It only edits registered building blocks; every rule is
/// validated against the live capability registry before it can be saved or enabled.
/// </summary>
public sealed partial class RuleEditorWindow : Window
{
    private readonly StateEngine _engine;
    private readonly Action? _afterSave;
    private readonly DispatcherTimer _refreshTimer =
        new() { Interval = TimeSpan.FromMilliseconds(700) };

    private bool _loading;
    private RuleDefinition? _current;
    private ConditionSpec? _condition;
    private ActionSpec? _action;
    private TransitionSpec? _transition;
    private object? _transitionItem;

    public RuleEditorWindow(StateEngine engine, Action? afterSave = null)
    {
        _engine = engine;
        _afterSave = afterSave;
        InitializeComponent();

        var palette = _engine.Registry.ForScope(EngineScope.RuleEditor);
        ConditionPalette.ItemsSource = palette
            .Where(capability => capability.Kind == EngineCapabilityKind.Condition).ToArray();
        ActionPalette.ItemsSource = palette
            .Where(capability => capability.Kind == EngineCapabilityKind.Action).ToArray();
        TransitionConditionPalette.ItemsSource = ConditionPalette.ItemsSource;
        TransitionActionPalette.ItemsSource = ActionPalette.ItemsSource;

        RefreshRules();
        _refreshTimer.Tick += (_, _) => RefreshDiagnostics();
        _refreshTimer.Start();
        RefreshDiagnostics();

        Closed += (_, _) =>
        {
            _refreshTimer.Stop();
            _afterSave?.Invoke();
        };
    }

    private void RefreshRules()
    {
        var selected = _current?.Id;
        RuleList.ItemsSource = _engine.Rules;
        if (selected is not null)
        {
            var rule = _engine.Rules.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, selected, StringComparison.OrdinalIgnoreCase));
            if (rule is not null)
            {
                RuleList.SelectedItem = rule;
                return;
            }
        }

        if (RuleList.Items.Count > 0)
            RuleList.SelectedIndex = 0;
        else
            LoadRule(null);
    }

    private void LoadRule(RuleDefinition? rule)
    {
        _loading = true;
        _current = rule;
        _condition = null;
        _action = null;
        _transition = null;
        _transitionItem = null;

        NameBox.Text = rule?.Name ?? "";
        DescriptionBox.Text = rule?.Description ?? "";
        PriorityBox.Text = (rule?.Priority ?? 0).ToString();
        TriggerBox.Text = rule is null ? "" : string.Join(", ", rule.Triggers);
        EnabledCheck.IsChecked = rule?.Enabled ?? true;
        MatchAnyCheck.IsChecked = rule?.MatchAnyTrigger ?? true;
        SelectCombo(RunStateBox, rule?.State.ToString() ?? "Active");
        SelectCombo(CallerScopeBox, rule?.CallerScope ?? "RuleEditor");
        SelectCombo(LogicBox, rule?.Logic.ToString() ?? "And");

        Bind(ConditionList, rule?.Conditions);
        Bind(ActionList, rule?.Actions);
        Bind(TransitionList, rule?.Transitions);
        ConditionParams.Children.Clear();
        ActionParams.Children.Clear();
        TransitionParams.Children.Clear();
        ConditionNegate.IsChecked = false;
        AwaitReplyCheck.IsChecked = false;
        ActionTimeoutBox.Text = "2000";

        _loading = false;
        UpdateValidation();
    }

    private static void Bind<T>(ListBox list, IReadOnlyList<T>? items)
    {
        list.ItemsSource = null;
        list.ItemsSource = items ?? (IReadOnlyList<T>)Array.Empty<T>();
    }

    private void ApplyRuleFields()
    {
        if (_loading || _current is null)
            return;

        _current.Name = NameBox.Text.Trim();
        _current.Description = DescriptionBox.Text.Trim();
        _current.Priority = int.TryParse(PriorityBox.Text, out var priority) ? priority : 0;
        _current.Triggers = TriggerBox.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries
                                                   | StringSplitOptions.TrimEntries).ToList();
        _current.Enabled = EnabledCheck.IsChecked == true;
        _current.MatchAnyTrigger = MatchAnyCheck.IsChecked == true;
        _current.CallerScope = SelectedCombo(CallerScopeBox, nameof(EngineScope.RuleEditor));
        _current.State = Enum.TryParse<RuleRunState>(SelectedCombo(RunStateBox, "Active"),
            out var state) ? state : RuleRunState.Active;
        _current.Logic = Enum.TryParse<EngineConditionLogic>(SelectedCombo(LogicBox, "And"),
            out var logic) ? logic : EngineConditionLogic.And;

        _engine.UpsertRule(_current);
        RuleList.Items.Refresh();
        UpdateValidation();
    }

    private void UpdateValidation()
    {
        if (_current is null)
        {
            ValidationText.Text = UiLanguage.T("Keine Regel ausgewählt.");
            ValidationText.Foreground = Brushes.Gray;
            return;
        }

        var errors = _engine.ValidateRule(_current);
        ValidationText.Text = errors.Length == 0
            ? UiLanguage.T("Regel gültig.")
            : UiLanguage.T("Ungültig:\n• ") + string.Join("\n• ", errors);
        ValidationText.Foreground = errors.Length == 0 ? Brushes.LightGreen : Brushes.OrangeRed;
    }

    private static void SelectCombo(ComboBox combo, string value)
    {
        var item = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(candidate =>
            string.Equals(candidate.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase));
        combo.SelectedItem = item ?? combo.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }

    private static string SelectedCombo(ComboBox combo, string fallback) =>
        (combo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? fallback;

    private EngineCapability? Capability(string id, EngineCapabilityKind kind) =>
        _engine.Registry.Capabilities.FirstOrDefault(capability =>
            capability.Kind == kind
            && string.Equals(capability.Id, id, StringComparison.OrdinalIgnoreCase));

    private void RenderParameters(
        StackPanel host,
        EngineCapability? capability,
        IDictionary<string, string> values,
        Action<string, string> changed)
    {
        host.Children.Clear();
        if (capability is null || capability.Parameters.Count == 0)
        {
            host.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Keine Parameter erforderlich."),
                Foreground = Brushes.Gray,
                FontSize = 11,
            });
            return;
        }

        foreach (var parameter in capability.Parameters)
        {
            host.Children.Add(new TextBlock
            {
                Text = parameter.Description ?? parameter.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 162)),
                Margin = new Thickness(0, 0, 0, 2),
            });
            var box = new TextBox
            {
                Text = values.TryGetValue(parameter.Name, out var value)
                    ? value
                    : parameter.Default ?? "",
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = parameter.Required ? "Pflichtparameter" : "Optional",
            };
            var name = parameter.Name;
            box.TextChanged += (_, _) => changed(name, box.Text);
            host.Children.Add(box);
        }
    }

    private static T? Selected<T>(ListBox list) where T : class =>
        list.SelectedItem as T;

    private void SetStatus(string message) => StatusText.Text = message;

    // ---- Rules ---------------------------------------------------------------------------------

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        var rule = new RuleDefinition { Name = UiLanguage.T("Neue Regel") };
        _engine.UpsertRule(rule);
        RefreshRules();
        RuleList.SelectedItem = rule;
        SetStatus(UiLanguage.T("Regel angelegt."));
    }

    private void OnDuplicateRule(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;
        var json = System.Text.Json.JsonSerializer.Serialize(_current);
        var copy = System.Text.Json.JsonSerializer.Deserialize<RuleDefinition>(json);
        if (copy is null)
            return;
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name += " (Kopie)";
        _engine.UpsertRule(copy);
        RefreshRules();
        RuleList.SelectedItem = copy;
        SetStatus(UiLanguage.T("Regel kopiert."));
    }

    private void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;
        _engine.RemoveRule(_current.Id);
        RefreshRules();
        SetStatus(UiLanguage.T("Regel entfernt."));
    }

    private void OnRuleSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        LoadRule((e.AddedItems.OfType<RuleDefinition>().FirstOrDefault() ?? _current));

    private void OnRuleFieldChanged(object sender, TextChangedEventArgs e) => ApplyRuleFields();

    private void OnRuleFieldChanged(object sender, SelectionChangedEventArgs e) => ApplyRuleFields();

    private void OnRuleFieldClick(object sender, RoutedEventArgs e) => ApplyRuleFields();

    // ---- Conditions and actions ---------------------------------------------------------------

    private void OnAddCondition(object sender, RoutedEventArgs e)
    {
        if (_current is null || ConditionPalette.SelectedItem is not EngineCapability capability)
            return;

        var condition = new ConditionSpec { Type = capability.Id };
        foreach (var parameter in capability.Parameters)
            condition.Parameters[parameter.Name] = parameter.Default ?? "";
        _current.Conditions.Add(condition);
        Bind(ConditionList, _current.Conditions);
        ConditionList.SelectedItem = condition;
        ApplyRuleFields();
    }

    private void OnRemoveCondition(object sender, RoutedEventArgs e)
    {
        if (_current is null || Selected<ConditionSpec>(ConditionList) is not { } condition)
            return;
        _current.Conditions.Remove(condition);
        Bind(ConditionList, _current.Conditions);
        ConditionParams.Children.Clear();
        ApplyRuleFields();
    }

    private void OnConditionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
            return;
        _condition = e.AddedItems.OfType<ConditionSpec>().FirstOrDefault();
        ConditionNegate.IsChecked = _condition?.Negate ?? false;
        RenderParameters(ConditionParams,
            _condition is null ? null : Capability(_condition.Type, EngineCapabilityKind.Condition),
            _condition?.Parameters ?? new Dictionary<string, string>(),
            (key, value) =>
            {
                if (_condition is not null)
                    _condition.Parameters[key] = value;
            });
    }

    private void OnConditionFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _condition is null)
            return;
        _condition.Negate = ConditionNegate.IsChecked == true;
        UpdateValidation();
    }

    private void OnAddAction(object sender, RoutedEventArgs e)
    {
        if (_current is null || ActionPalette.SelectedItem is not EngineCapability capability)
            return;

        var action = new ActionSpec { Type = capability.Id, TimeoutMs = 2000 };
        foreach (var parameter in capability.Parameters)
            action.Parameters[parameter.Name] = parameter.Default ?? "";
        _current.Actions.Add(action);
        Bind(ActionList, _current.Actions);
        ActionList.SelectedItem = action;
        ApplyRuleFields();
    }

    private void OnRemoveAction(object sender, RoutedEventArgs e)
    {
        if (_current is null || Selected<ActionSpec>(ActionList) is not { } action)
            return;
        _current.Actions.Remove(action);
        Bind(ActionList, _current.Actions);
        ActionParams.Children.Clear();
        ApplyRuleFields();
    }

    private void OnActionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
            return;
        _action = e.AddedItems.OfType<ActionSpec>().FirstOrDefault();
        AwaitReplyCheck.IsChecked = _action?.AwaitReply ?? false;
        ActionTimeoutBox.Text = (_action?.TimeoutMs ?? 2000).ToString();
        RenderParameters(ActionParams,
            _action is null ? null : Capability(_action.Type, EngineCapabilityKind.Action),
            _action?.Parameters ?? new Dictionary<string, string>(),
            (key, value) =>
            {
                if (_action is not null)
                    _action.Parameters[key] = value;
            });
    }

    private void OnActionFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _action is null)
            return;
        _action.AwaitReply = AwaitReplyCheck.IsChecked == true;
        _action.TimeoutMs = int.TryParse(ActionTimeoutBox.Text, out var timeout) ? timeout : 2000;
        ActionTimeoutBox.Text = _action.TimeoutMs.ToString();
        UpdateValidation();
    }

    // ---- Transitions --------------------------------------------------------------------------

    private void OnAddTransition(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;
        var transition = new TransitionSpec { StateName = "state" };
        _current.Transitions.Add(transition);
        Bind(TransitionList, _current.Transitions);
        TransitionList.SelectedItem = transition;
        ApplyRuleFields();
    }

    private void OnRemoveTransition(object sender, RoutedEventArgs e)
    {
        if (_current is null || Selected<TransitionSpec>(TransitionList) is not { } transition)
            return;
        _current.Transitions.Remove(transition);
        Bind(TransitionList, _current.Transitions);
        TransitionParams.Children.Clear();
        ApplyRuleFields();
    }

    private void OnTransitionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
            return;
        _transition = e.AddedItems.OfType<TransitionSpec>().FirstOrDefault();
        TransitionStateBox.Text = _transition?.StateName ?? "";
        TransitionFromBox.Text = _transition?.From ?? "";
        TransitionToBox.Text = _transition?.To ?? "";
        TransitionEventBox.Text = _transition?.Event ?? "";
        Bind(TransitionConditionList, _transition?.Conditions);
        Bind(TransitionActionList, _transition?.Actions);
        TransitionParams.Children.Clear();
    }

    private void OnTransitionFieldChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _transition is null)
            return;
        _transition.StateName = TransitionStateBox.Text.Trim();
        _transition.From = TransitionFromBox.Text.Trim();
        _transition.To = TransitionToBox.Text.Trim();
        _transition.Event = TransitionEventBox.Text.Trim();
        TransitionList.Items.Refresh();
        UpdateValidation();
    }

    private void OnAddTransitionCondition(object sender, RoutedEventArgs e)
    {
        if (_transition is null
            || TransitionConditionPalette.SelectedItem is not EngineCapability capability)
            return;
        var condition = new ConditionSpec { Type = capability.Id };
        foreach (var parameter in capability.Parameters)
            condition.Parameters[parameter.Name] = parameter.Default ?? "";
        _transition.Conditions.Add(condition);
        Bind(TransitionConditionList, _transition.Conditions);
        TransitionConditionList.SelectedItem = condition;
    }

    private void OnRemoveTransitionCondition(object sender, RoutedEventArgs e)
    {
        if (_transition is null
            || Selected<ConditionSpec>(TransitionConditionList) is not { } condition)
            return;
        _transition.Conditions.Remove(condition);
        Bind(TransitionConditionList, _transition.Conditions);
        TransitionParams.Children.Clear();
    }

    private void OnAddTransitionAction(object sender, RoutedEventArgs e)
    {
        if (_transition is null
            || TransitionActionPalette.SelectedItem is not EngineCapability capability)
            return;
        var action = new ActionSpec { Type = capability.Id, TimeoutMs = 2000 };
        foreach (var parameter in capability.Parameters)
            action.Parameters[parameter.Name] = parameter.Default ?? "";
        _transition.Actions.Add(action);
        Bind(TransitionActionList, _transition.Actions);
        TransitionActionList.SelectedItem = action;
    }

    private void OnRemoveTransitionAction(object sender, RoutedEventArgs e)
    {
        if (_transition is null || Selected<ActionSpec>(TransitionActionList) is not { } action)
            return;
        _transition.Actions.Remove(action);
        Bind(TransitionActionList, _transition.Actions);
        TransitionParams.Children.Clear();
    }

    private void OnTransitionItemSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
            return;

        _transitionItem = ReferenceEquals(sender, TransitionConditionList)
            ? e.AddedItems.OfType<ConditionSpec>().FirstOrDefault()
            : e.AddedItems.OfType<ActionSpec>().FirstOrDefault();

        var capability = _transitionItem switch
        {
            ConditionSpec condition => Capability(condition.Type, EngineCapabilityKind.Condition),
            ActionSpec action => Capability(action.Type, EngineCapabilityKind.Action),
            _ => null,
        };
        RenderParameters(TransitionParams, capability,
            _transitionItem switch
            {
                ConditionSpec condition => condition.Parameters,
                ActionSpec action => action.Parameters,
                _ => new Dictionary<string, string>(),
            },
            (key, value) =>
            {
                if (_transitionItem is ConditionSpec condition)
                    condition.Parameters[key] = value;
                else if (_transitionItem is ActionSpec action)
                    action.Parameters[key] = value;
            });
    }

    // ---- Execution, persistence and diagnostics ------------------------------------------------

    private void SetRuleState(RuleRunState state)
    {
        if (_current is null)
            return;
        ApplyRuleFields();
        _engine.SetRuleState(_current.Id, state);
        _current.State = state;
        SelectCombo(RunStateBox, state.ToString());
        SetStatus(UiLanguage.TFormat($"Regel „{_current.Name}“: {state}."));
        RefreshDiagnostics();
    }

    private void OnActivate(object sender, RoutedEventArgs e) => SetRuleState(RuleRunState.Active);

    private void OnPause(object sender, RoutedEventArgs e) => SetRuleState(RuleRunState.Paused);

    private void OnStopRule(object sender, RoutedEventArgs e) => SetRuleState(RuleRunState.Stopped);

    private void OnSimulate(object sender, RoutedEventArgs e)
    {
        ApplyRuleFields();
        var name = SimNameBox.Text.Trim();
        if (name.Length == 0)
        {
            SimulationText.Text = UiLanguage.T("Bitte einen Ereignisnamen eingeben.");
            return;
        }

        var source = string.IsNullOrWhiteSpace(SimSourceBox.Text) ? "test" : SimSourceBox.Text.Trim();
        _engine.Simulate(EngineEvent.Create(source, name, SimPayloadBox.Text));
        _engine.WaitForIdle(1500);
        SimulationText.Text = UiLanguage.TFormat($"Simuliert: {source}:{name} – Ergebnis im Protokoll.");
        RefreshDiagnostics();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        ApplyRuleFields();
        _engine.Save(out var error);
        SetStatus(error is null ? UiLanguage.T("state-engine.json gespeichert.") : UiLanguage.TFormat($"Speichern fehlgeschlagen: {error}"));
        RefreshDiagnostics();
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        _engine.Reload(out var warning);
        RefreshRules();
        RefreshDiagnostics();
        SetStatus(warning is null ? UiLanguage.T("Regeln neu geladen.") : UiLanguage.TFormat($"Neu laden: {warning}"));
    }

    private void OnClearLog(object sender, RoutedEventArgs e)
    {
        _engine.Runtime.ClearLog();
        RefreshDiagnostics();
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        UpdateValidation();
        RefreshDiagnostics();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void RefreshDiagnostics()
    {
        var pending = _engine.Runtime.PendingSnapshot().Count(item =>
            item.Status == PendingOperationStatus.Pending);
        StatusText.Text =
            UiLanguage.TFormat($"Engine: {(_engine.IsRunning ? "läuft" : "gestoppt")} · ")
            + UiLanguage.TFormat($"Auslastung: {(_engine.IsIdle ? "leer" : "aktiv")} · ")
            + UiLanguage.TFormat($"verarbeitet: {_engine.ProcessedCount} · verworfen: {_engine.DroppedCount} · ")
            + UiLanguage.TFormat($"Rekursionen: {_engine.RecursionCount} · ausstehend: {pending}");

        StateList.ItemsSource = _engine.Runtime.SnapshotStates()
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => $"{pair.Key} = {pair.Value}")
            .ToArray();

        LogList.ItemsSource = _engine.Runtime.Log(200)
            .Select(entry => $"{entry.Timestamp:HH:mm:ss.fff} [{entry.Level}] "
                             + $"{entry.RuleId}: {entry.Message}")
            .ToArray();
        if (LogList.Items.Count > 0)
            LogList.ScrollIntoView(LogList.Items[LogList.Items.Count - 1]);
    }
}
