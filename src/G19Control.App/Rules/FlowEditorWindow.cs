using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using G19Control.Core.StateEngine;
using G19Control.App.Localization;

namespace G19Control.App.Rules;

/// <summary>
/// Block-based view of the central state machine. Blocks are draggable nodes on a canvas and their
/// links describe the flow: trigger → conditions → actions → state transition. Saving translates the
/// graph into ordinary <see cref="RuleDefinition"/> objects, so both editors edit the same rules.
/// </summary>
public sealed partial class FlowEditorWindow : Window
{
    private enum FlowKind { Trigger, Condition, Action, State }

    private sealed record PaletteItem(string Label, FlowKind Kind, string TypeId,
        IReadOnlyList<EngineParameter> Parameters)
    {
        public override string ToString() => Label;
    }

    private sealed class FlowBlock
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public FlowKind Kind { get; init; }
        public string TypeId { get; init; } = "";
        public string Label { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public Dictionary<string, string> Parameters { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Border? Visual { get; set; }
    }

    private sealed record FlowLink(string FromId, string ToId, Line Visual);

    private readonly StateEngine _engine;
    private readonly List<FlowBlock> _blocks = [];
    private readonly List<FlowLink> _links = [];

    private FlowBlock? _selected;
    private FlowBlock? _connectSource;
    private FlowBlock? _dragBlock;
    private Point _dragOffset;
    private bool _connectMode;

    public FlowEditorWindow(StateEngine engine)
    {
        _engine = engine;
        InitializeComponent();
        BuildPalette();
        LoadFromRules();
    }

    private void BuildPalette()
    {
        var items = new List<PaletteItem>();
        var scope = EngineScope.RuleEditor;
        var capabilities = _engine.Registry.ForScope(scope);

        foreach (var eventCapability in capabilities.Where(c => c.Kind == EngineCapabilityKind.Event))
        {
            items.Add(new PaletteItem(eventCapability.Label, FlowKind.Trigger,
                eventCapability.Id, eventCapability.Parameters));
        }

        foreach (var condition in capabilities.Where(c => c.Kind == EngineCapabilityKind.Condition))
        {
            items.Add(new PaletteItem(condition.Label, FlowKind.Condition,
                condition.Id, condition.Parameters));
        }

        foreach (var action in capabilities.Where(c => c.Kind == EngineCapabilityKind.Action))
        {
            items.Add(new PaletteItem(action.Label, FlowKind.Action,
                action.Id, action.Parameters));
        }

        items.Add(new PaletteItem(UiLanguage.T("Zustand setzen"), FlowKind.State, "state.set",
        [
            new EngineParameter("state", "text", true, "state", null, UiLanguage.T("Name der Zustandsvariablen")),
            new EngineParameter("value", "text", true, "", null, UiLanguage.T("Neuer Wert")),
            new EngineParameter("from", "text", false, "", null, UiLanguage.T("Nur von diesem Wert aus")),
        ]));

        Palette.ItemsSource = items.OrderBy(item => item.Kind).ThenBy(item => item.Label).ToArray();
    }

    // ---- Graph rendering ------------------------------------------------------------------------

    private FlowBlock AddBlock(PaletteItem item, double x, double y)
    {
        var block = new FlowBlock
        {
            Kind = item.Kind,
            TypeId = item.TypeId,
            Label = item.Label,
            X = Math.Max(0, x),
            Y = Math.Max(0, y),
        };
        foreach (var parameter in item.Parameters)
            block.Parameters[parameter.Name] = parameter.Default ?? "";

        _blocks.Add(block);
        Render();
        Select(block);
        return block;
    }

    private void Render()
    {
        FlowCanvas.Children.Clear();

        foreach (var link in _links)
        {
            var from = _blocks.FirstOrDefault(b => b.Id == link.FromId);
            var to = _blocks.FirstOrDefault(b => b.Id == link.ToId);
            if (from is null || to is null)
                continue;
            link.Visual.X1 = from.X + 150;
            link.Visual.Y1 = from.Y + 28;
            link.Visual.X2 = to.X;
            link.Visual.Y2 = to.Y + 28;
            FlowCanvas.Children.Add(link.Visual);
        }

        foreach (var block in _blocks)
        {
            var visual = CreateVisual(block);
            block.Visual = visual;
            FlowCanvas.Children.Add(visual);
        }
    }

    private Border CreateVisual(FlowBlock block)
    {
        var color = block.Kind switch
        {
            FlowKind.Trigger => Color.FromRgb(0x4F, 0xC3, 0xF7),
            FlowKind.Condition => Color.FromRgb(0xE5, 0xC0, 0x7A),
            FlowKind.Action => Color.FromRgb(0x8F, 0xD6, 0x94),
            _ => Color.FromRgb(0xC7, 0x9B, 0xE8),
        };

        var panel = new StackPanel { Margin = new Thickness(8, 5, 8, 5) };
        panel.Children.Add(new TextBlock
        {
            Text = block.Kind.ToString().ToUpperInvariant() + " · " + block.TypeId,
            Foreground = new SolidColorBrush(color),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
        });
        panel.Children.Add(new TextBlock
        {
            Text = block.Label,
            Foreground = Brushes.White,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        panel.Children.Add(new TextBlock
        {
            Text = Summary(block),
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA2)),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var border = new Border
        {
            Child = panel,
            Width = 150,
            Height = 56,
            Background = new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x2D)),
            BorderBrush = new SolidColorBrush(color),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Cursor = Cursors.Hand,
        };
        Canvas.SetLeft(border, block.X);
        Canvas.SetTop(border, block.Y);
        border.MouseLeftButtonDown += (_, e) => OnBlockDown(block, e);
        border.MouseMove += (_, e) => OnBlockMove(block, e);
        border.MouseLeftButtonUp += (_, e) => OnBlockUp(block, e);
        return border;
    }

    private static string Summary(FlowBlock block)
    {
        var parts = block.Parameters
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Take(2)
            .Select(p => p.Value);
        var text = string.Join(", ", parts);
        return text.Length == 0 ? "Parameter setzen" : text;
    }

    // ---- Interaction ---------------------------------------------------------------------------

    private void Select(FlowBlock? block)
    {
        if (_selected?.Visual is not null)
            _selected.Visual.BorderThickness = new Thickness(1);
        _selected = block;
        if (_selected?.Visual is not null)
            _selected.Visual.BorderThickness = new Thickness(3);
        RenderProperties();
    }

    private void OnCanvasClick(object sender, MouseButtonEventArgs e)
    {
        if (Palette.SelectedItem is not PaletteItem item)
        {
            Select(null);
            return;
        }

        var point = e.GetPosition(FlowCanvas);
        AddBlock(item, point.X, point.Y);
    }

    private void OnBlockDown(FlowBlock block, MouseButtonEventArgs e)
    {
        e.Handled = true;

        if (_connectMode)
        {
            if (_connectSource is null)
            {
                _connectSource = block;
                StatusText.Text = UiLanguage.TFormat($"Verbinde von „{block.Label}“ – Zielblock wählen.");
            }
            else if (!ReferenceEquals(_connectSource, block))
            {
                if (!_links.Any(link => link.FromId == _connectSource.Id
                                        && link.ToId == block.Id))
                {
                    _links.Add(new FlowLink(_connectSource.Id, block.Id, new Line
                    {
                        Stroke = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x78)),
                        StrokeThickness = 2,
                    }));
                    Render();
                }
                _connectSource = null;
                _connectMode = false;
                ConnectButton.Background = Brushes.Transparent;
                StatusText.Text = UiLanguage.T("Verbindung erstellt.");
            }
            return;
        }

        Select(block);
        _dragBlock = block;
        _dragOffset = e.GetPosition(FlowCanvas);
        _dragOffset = new Point(_dragOffset.X - block.X, _dragOffset.Y - block.Y);
        block.Visual?.CaptureMouse();
    }

    private void OnBlockMove(FlowBlock block, MouseEventArgs e)
    {
        if (!ReferenceEquals(_dragBlock, block) || block.Visual is null)
            return;
        var point = e.GetPosition(FlowCanvas);
        block.X = Math.Max(0, point.X - _dragOffset.X);
        block.Y = Math.Max(0, point.Y - _dragOffset.Y);
        Canvas.SetLeft(block.Visual, block.X);
        Canvas.SetTop(block.Visual, block.Y);
        foreach (var link in _links.Where(l => l.FromId == block.Id || l.ToId == block.Id))
        {
            var from = _blocks.FirstOrDefault(b => b.Id == link.FromId);
            var to = _blocks.FirstOrDefault(b => b.Id == link.ToId);
            if (from is null || to is null)
                continue;
            link.Visual.X1 = from.X + 150;
            link.Visual.Y1 = from.Y + 28;
            link.Visual.X2 = to.X;
            link.Visual.Y2 = to.Y + 28;
        }
    }

    private void OnBlockUp(FlowBlock block, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(_dragBlock, block))
        {
            block.Visual?.ReleaseMouseCapture();
            _dragBlock = null;
        }
    }

    private void RenderProperties()
    {
        PropertyFields.Children.Clear();
        if (_selected is null)
        {
            BlockInfo.Text = UiLanguage.T("Kein Block ausgewählt.");
            return;
        }

        BlockInfo.Text = $"{_selected.Kind}: {_selected.Label}\nTypeId: {_selected.TypeId}";

        var nameLabel = new TextBlock
        {
            Text = UiLanguage.T("Anzeigename"),
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA2)),
        };
        PropertyFields.Children.Add(nameLabel);
        var nameBox = new TextBox { Text = _selected.Label, Margin = new Thickness(0, 2, 0, 8) };
        nameBox.TextChanged += (_, _) =>
        {
            _selected.Label = nameBox.Text;
            Render();
            Select(_selected);
        };
        PropertyFields.Children.Add(nameBox);

        var parameters = _selected.Kind == FlowKind.State
            ? Palette.ItemsSource.OfType<PaletteItem>()
                .First(item => item.Kind == FlowKind.State).Parameters
            : _engine.Registry.Capabilities.FirstOrDefault(capability =>
                    capability.Kind == (_selected.Kind switch
                    {
                        FlowKind.Trigger => EngineCapabilityKind.Event,
                        FlowKind.Condition => EngineCapabilityKind.Condition,
                        _ => EngineCapabilityKind.Action,
                    })
                    && string.Equals(capability.Id, _selected.TypeId,
                        StringComparison.OrdinalIgnoreCase))?.Parameters
              ?? Array.Empty<EngineParameter>();

        foreach (var parameter in parameters)
        {
            PropertyFields.Children.Add(new TextBlock
            {
                Text = parameter.Description ?? parameter.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA2)),
            });
            var box = new TextBox
            {
                Text = _selected.Parameters.GetValueOrDefault(parameter.Name)
                       ?? parameter.Default ?? "",
                Margin = new Thickness(0, 2, 0, 8),
            };
            var key = parameter.Name;
            box.TextChanged += (_, _) =>
            {
                _selected.Parameters[key] = box.Text;
                if (_selected.Visual is not null)
                {
                    var panel = (StackPanel)_selected.Visual.Child;
                    if (panel.Children.Count > 2 && panel.Children[2] is TextBlock summary)
                        summary.Text = Summary(_selected);
                }
            };
            PropertyFields.Children.Add(box);
        }
    }

    // ---- Toolbar --------------------------------------------------------------------------------

    private void OnAddBlock(object sender, RoutedEventArgs e)
    {
        if (Palette.SelectedItem is not PaletteItem item)
        {
            StatusText.Text = UiLanguage.T("Erst einen Baustein in der linken Liste wählen.");
            return;
        }
        var index = _blocks.Count;
        AddBlock(item, 40 + (index % 5) * 190, 40 + (index / 5) * 90);
    }

    private void OnConnectMode(object sender, RoutedEventArgs e)
    {
        _connectMode = !_connectMode;
        _connectSource = null;
        ConnectButton.Background = _connectMode
            ? new SolidColorBrush(Color.FromRgb(0x2F, 0x5F, 0x7F))
            : Brushes.Transparent;
        StatusText.Text = _connectMode
            ? UiLanguage.T("Verbinden aktiv: Startblock, dann Zielblock klicken.")
            : UiLanguage.T("Verbinden beendet.");
    }

    private void OnDeleteBlock(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
            return;
        _links.RemoveAll(link => link.FromId == _selected.Id || link.ToId == _selected.Id);
        _blocks.Remove(_selected);
        Select(null);
        Render();
        StatusText.Text = UiLanguage.T("Block entfernt.");
    }

    private void OnArrange(object sender, RoutedEventArgs e)
    {
        var columns = _blocks
            .Where(block => block.Kind == FlowKind.Trigger)
            .OrderBy(block => block.Label, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        for (var i = 0; i < columns.Length; i++)
        {
            var x = 40 + i * 260;
            var y = 40;
            var visited = new HashSet<string>();
            var queue = new Queue<string>();
            queue.Enqueue(columns[i].Id);
            visited.Add(columns[i].Id);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var block = _blocks.First(b => b.Id == current);
                block.X = x;
                block.Y = y;
                y += 78;
                foreach (var link in _links.Where(l => l.FromId == current))
                {
                    if (!visited.Add(link.ToId))
                        continue;
                    queue.Enqueue(link.ToId);
                }
            }
        }
        Render();
        StatusText.Text = UiLanguage.T("Blöcke angeordnet.");
    }

    // ---- Persistence ----------------------------------------------------------------------------

    private List<RuleDefinition> BuildRules()
    {
        var rules = new List<RuleDefinition>();
        foreach (var trigger in _blocks.Where(block => block.Kind == FlowKind.Trigger))
        {
            var source = trigger.Parameters.GetValueOrDefault("source", "");
            var name = trigger.Parameters.GetValueOrDefault("name", "");
            var rule = new RuleDefinition
            {
                Name = string.IsNullOrWhiteSpace(trigger.Label) ? trigger.TypeId : trigger.Label,
                Description = UiLanguage.T("Aus dem Ablauf-Editor"),
            };
            rule.Triggers.Add(string.IsNullOrWhiteSpace(name)
                ? trigger.TypeId
                : string.IsNullOrWhiteSpace(source) ? name : UiLanguage.TFormat($"{source}:{name}"));

            var visited = new HashSet<string> { trigger.Id };
            var queue = new Queue<string>();
            queue.Enqueue(trigger.Id);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var link in _links.Where(link => link.FromId == current))
                {
                    if (!visited.Add(link.ToId))
                        continue;
                    var block = _blocks.FirstOrDefault(b => b.Id == link.ToId);
                    if (block is null)
                        continue;
                    switch (block.Kind)
                    {
                        case FlowKind.Condition:
                            rule.Conditions.Add(new ConditionSpec
                            {
                                Type = block.TypeId,
                                Parameters = new Dictionary<string, string>(block.Parameters),
                            });
                            break;
                        case FlowKind.Action:
                            rule.Actions.Add(new ActionSpec
                            {
                                Type = block.TypeId,
                                Parameters = new Dictionary<string, string>(block.Parameters),
                            });
                            break;
                        case FlowKind.State:
                            rule.Transitions.Add(new TransitionSpec
                            {
                                StateName = block.Parameters.GetValueOrDefault("state", "state"),
                                From = block.Parameters.GetValueOrDefault("from", ""),
                                To = block.Parameters.GetValueOrDefault("value", block.Label),
                            });
                            break;
                    }
                    queue.Enqueue(block.Id);
                }
            }
            rules.Add(rule);
        }
        return rules;
    }

    private void LoadFromRules()
    {
        _blocks.Clear();
        _links.Clear();

        var stateItem = Palette.ItemsSource.OfType<PaletteItem>()
            .First(item => item.Kind == FlowKind.State);

        var x = 40;
        foreach (var rule in _engine.Rules)
        {
            var triggerItem = Palette.ItemsSource.OfType<PaletteItem>()
                .FirstOrDefault(item => item.Kind == FlowKind.Trigger
                    && (rule.Triggers.Any(t => t.EndsWith(item.TypeId, StringComparison.OrdinalIgnoreCase))
                        || item.TypeId.Equals(rule.Name, StringComparison.OrdinalIgnoreCase)))
                ?? Palette.ItemsSource.OfType<PaletteItem>()
                    .First(item => item.Kind == FlowKind.Trigger);

            var previous = AddBlockRaw(triggerItem, x, 40);
            previous.Label = rule.Name;
            var rawEvent = rule.Triggers.FirstOrDefault() ?? triggerItem.TypeId;
            var separator = rawEvent.IndexOf(':');
            previous.Parameters["source"] = separator > 0 ? rawEvent[..separator] : "";
            previous.Parameters["name"] = separator > 0 ? rawEvent[(separator + 1)..] : rawEvent;

            var y = 110;
            foreach (var condition in rule.Conditions)
            {
                var item = FindPaletteItem(EngineCapabilityKind.Condition, condition.Type);
                if (item is null)
                    continue;
                var block = AddBlockRaw(item, x, y);
                CopyParameters(block, condition.Parameters);
                Link(previous, block);
                previous = block;
                y += 78;
            }

            foreach (var action in rule.Actions)
            {
                var item = FindPaletteItem(EngineCapabilityKind.Action, action.Type);
                if (item is null)
                    continue;
                var block = AddBlockRaw(item, x, y);
                CopyParameters(block, action.Parameters);
                Link(previous, block);
                previous = block;
                y += 78;
            }

            foreach (var transition in rule.Transitions)
            {
                var block = AddBlockRaw(stateItem, x, y);
                block.Parameters["state"] = transition.StateName;
                block.Parameters["from"] = transition.From;
                block.Parameters["value"] = transition.To;
                block.Label = transition.To;
                Link(previous, block);
                previous = block;
                y += 78;
            }
            x += 260;
        }

        Render();
        Select(null);
    }

    private PaletteItem? FindPaletteItem(EngineCapabilityKind kind, string id) =>
        Palette.ItemsSource.OfType<PaletteItem>().FirstOrDefault(item =>
            item.Kind == (kind == EngineCapabilityKind.Event ? FlowKind.Trigger
                : kind == EngineCapabilityKind.Condition ? FlowKind.Condition : FlowKind.Action)
            && string.Equals(item.TypeId, id, StringComparison.OrdinalIgnoreCase));

    private FlowBlock AddBlockRaw(PaletteItem item, double x, double y)
    {
        var block = new FlowBlock
        {
            Kind = item.Kind,
            TypeId = item.TypeId,
            Label = item.Label,
            X = x,
            Y = y,
        };
        foreach (var parameter in item.Parameters)
            block.Parameters[parameter.Name] = parameter.Default ?? "";
        _blocks.Add(block);
        return block;
    }

    private void CopyParameters(FlowBlock block, IReadOnlyDictionary<string, string> source)
    {
        foreach (var pair in source)
            block.Parameters[pair.Key] = pair.Value;
    }

    private void Link(FlowBlock from, FlowBlock to) => _links.Add(new FlowLink(from.Id, to.Id,
        new Line
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x78)),
            StrokeThickness = 2,
        }));

    private void Apply()
    {
        var rules = BuildRules();
        _engine.SetRules(rules);
        StatusText.Text = UiLanguage.TFormat($"{rules.Count} Regel(n) aus dem Ablauf übernommen.");
    }

    private void OnApply(object sender, RoutedEventArgs e) => Apply();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        Apply();
        _engine.Save(out var error);
        StatusText.Text = error is null
            ? UiLanguage.T("Ablauf gespeichert (state-engine.json).")
            : UiLanguage.T("Speichern fehlgeschlagen: ") + error;
    }

    private void OnLoadFromRules(object sender, RoutedEventArgs e)
    {
        LoadFromRules();
        StatusText.Text = UiLanguage.T("Graph aus den aktuellen Regeln neu aufgebaut.");
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        _engine.Reload(out var warning);
        LoadFromRules();
        StatusText.Text = warning is null ? UiLanguage.T("Ablauf neu geladen.") : UiLanguage.T("Neu laden: ") + warning;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
