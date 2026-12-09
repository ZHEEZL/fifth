using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GraphLab.Core;

namespace GraphLab;

/// <summary>Боковая панель: выбор алгоритма и пошаговый просмотр его работы.</summary>
public sealed class Sidebar : DockPanel
{
    private static readonly (string Key, string Label)[] AlgorithmOptions =
        [("bfs", "В ширину"), ("dfs", "В глубину"), ("dijkstra", "Кратчайший путь")];
    private static readonly (NeighborOrder Order, string Label)[] Orders =
        [(NeighborOrder.ByName, "по имени"), (NeighborOrder.ByWeight, "по весу ребра")];
    private static readonly Dictionary<AlgorithmKind, string> Notes = new()
    {
        [AlgorithmKind.Bfs] = "Обход слоями: сначала все соседи начальной вершины, затем их соседи и так далее",
        [AlgorithmKind.Dfs] = "Обход вглубь: идём к первому непосещённому соседу, а когда их нет — возвращаемся назад",
        [AlgorithmKind.Dijkstra] = "Алгоритм Дейкстры: путь с наименьшей суммой весов между двумя вершинами",
    };
    private const string Placeholder =
        "Выберите алгоритм и вершины, затем нажмите «Запустить» или F5. " +
        "Шаги листаются кнопками или стрелками ← →, пробел включает автопоказ.";
    private static readonly Dictionary<string, double> ColumnWidths = new()
    {
        ["Вершина"] = 64, ["№"] = 36, ["Состояние"] = 92, ["Предок"] = 60, ["Вес пути"] = 68,
        ["Метка"] = 60, ["Выделена"] = 68,
    };

    private readonly MainWindow _app;
    private readonly Segmented _switch;
    private readonly TextBlock _note;
    private readonly ComboBox _startBox, _targetBox, _orderBox;
    private readonly Control[] _targetRow, _orderRow;
    private readonly FlatButton _runButton;
    private readonly TextBlock _title, _counter;
    private readonly FlatButton _firstButton, _prevButton, _playButton, _nextButton, _lastButton;
    private readonly Slider _delay;
    private readonly TextBlock _delayLabel;
    private readonly TextBlock _caption, _text, _structure;
    private readonly Segmented _viewSwitch;
    private readonly Panel _views;
    private readonly Control _tableHost, _logHost;
    private readonly PlainTable _table, _log;
    private List<int> _ids = [];
    private bool _updating;

    public Sidebar(MainWindow app)
    {
        _app = app;
        Background = T.Surface;
        LastChildFill = true;
        const double pad = 16;

        // --- выбор алгоритма ---
        var top = new StackPanel { Margin = new Thickness(pad, pad, pad, 0) };
        top.Children.Add(T.Label("Алгоритм", T.FontSizeTitle, bold: true));
        _switch = new Segmented(AlgorithmOptions, OnAlgorithm) { Margin = new Thickness(0, 8, 0, 0) };
        top.Children.Add(_switch);
        _note = T.Label(Notes[AlgorithmKind.Bfs], T.FontSizeSmall, T.Muted, wrap: true);
        _note.Margin = new Thickness(0, 8, 0, 0);
        top.Children.Add(_note);

        var form = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            Margin = new Thickness(0, 12, 0, 0),
        };
        _startBox = Combo(OnStart);
        _targetBox = Combo(OnTarget);
        _orderBox = Combo(OnOrder);
        _updating = true;
        _orderBox.ItemsSource = Orders.Select(o => o.Label).ToList();
        _orderBox.SelectedIndex = 0;
        _updating = false;
        var rows = new List<Control[]>();
        foreach (var (row, text, box) in new[] { (0, "Начало", _startBox), (1, "Конец", _targetBox), (2, "Соседи", _orderBox) })
        {
            var label = T.Label(text, color: T.InkSoft);
            label.Margin = new Thickness(0, 4, 12, 4);
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            form.Children.Add(label);
            form.Children.Add(box);
            rows.Add([label, box]);
        }
        _targetRow = rows[1];
        _orderRow = rows[2];
        top.Children.Add(form);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        _runButton = new FlatButton("Запустить", () => app.RunAlgorithm(), ButtonKind.Primary, new Thickness(16, 6), "F5");
        actions.Children.Add(_runButton);
        actions.Children.Add(new FlatButton("Сбросить", app.ClearRun, padding: new Thickness(12, 6)));
        top.Children.Add(actions);
        AddTop(top);

        var rule = T.Rule();
        rule.Margin = new Thickness(0, pad, 0, 0);
        AddTop(rule);

        // --- ход алгоритма ---
        var steps = new DockPanel { Margin = new Thickness(pad) };
        Children.Add(steps);

        var head = new DockPanel();
        _counter = T.Label("", T.FontSizeSmall, T.Muted);
        DockPanel.SetDock(_counter, Avalonia.Controls.Dock.Right);
        head.Children.Add(_counter);
        _title = T.Label("Ход алгоритма", T.FontSizeTitle, bold: true);
        head.Children.Add(_title);
        Stack(steps, head);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        _firstButton = StepControl(controls, "«", app.FirstStep, "К первому шагу — Home");
        _prevButton = StepControl(controls, "‹ Назад", app.PrevStep, "Предыдущий шаг — ←");
        _playButton = StepControl(controls, "Авто", app.ToggleAutoplay, "Автопоказ — пробел");
        _playButton.MinWidth = 64; // «Авто» и «Пауза» не сдвигают соседние кнопки
        _nextButton = StepControl(controls, "Вперёд ›", app.NextStep, "Следующий шаг — →");
        _lastButton = StepControl(controls, "»", app.LastStep, "К последнему шагу — End");
        Stack(steps, controls);

        var speed = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var speedLabel = T.Label("Пауза автопоказа", T.FontSizeSmall, T.Muted);
        DockPanel.SetDock(speedLabel, Avalonia.Controls.Dock.Left);
        speed.Children.Add(speedLabel);
        _delayLabel = T.Label("", T.FontSizeSmall, T.InkSoft);
        _delayLabel.MinWidth = 28;
        DockPanel.SetDock(_delayLabel, Avalonia.Controls.Dock.Right);
        speed.Children.Add(_delayLabel);
        _delay = new Slider
        {
            Minimum = 0.2,
            Maximum = 2.0,
            Value = 0.8,
            Focusable = false, // стрелки листают шаги, а не двигают ползунок
            Margin = new Thickness(12, -8, 8, -8),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _delay.ValueChanged += (_, _) => ShowDelay();
        speed.Children.Add(_delay);
        ShowDelay();
        Stack(steps, speed);

        var card = new StackPanel();
        _caption = T.Label("Пошаговая демонстрация", bold: true, wrap: true);
        _text = T.Label(Placeholder, wrap: true);
        _text.Margin = new Thickness(0, 4, 0, 0);
        _structure = T.Label("", T.FontSizeSmall, T.InkSoft, wrap: true);
        _structure.Margin = new Thickness(0, 8, 0, 0);
        card.Children.Add(_caption);
        card.Children.Add(_text);
        card.Children.Add(_structure);
        Stack(steps, new Border
        {
            Background = T.Bg,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 12, 0, 0),
            Child = card,
        });

        // --- таблица вершин или список шагов: одно место на двоих ---
        _viewSwitch = new Segmented([("table", "Вершины"), ("log", "Все шаги")], ShowView)
        {
            Margin = new Thickness(0, 16, 0, 8),
        };
        Stack(steps, _viewSwitch);

        _table = new PlainTable { Stretch = true };
        _tableHost = Framed(_table);
        _log = new PlainTable { Stretch = true, ShowHeader = false, RowHeight = 26 };
        _log.SetColumns([new TableColumn("", 44, TextAlignment.Right), new TableColumn("", 240, TextAlignment.Left)]);
        _log.RowPressed += OnLogPressed;
        _logHost = Framed(_log);
        _views = new Panel { Children = { _tableHost, _logHost } };
        steps.Children.Add(_views);

        ApplyAlgorithm();
        ClearRun();
    }

    public AlgorithmKind Algorithm { get; private set; } = AlgorithmKind.Bfs;
    public int? StartId { get; set; }
    public int? TargetId { get; set; }
    public Run? Run { get; private set; }

    public int DelayMs => (int)(_delay.Value * 1000);

    public NeighborOrder Order => _orderBox.SelectedIndex >= 0 ? Orders[_orderBox.SelectedIndex].Order : NeighborOrder.ByName;

    // --- конструкторы ---------------------------------------------------------

    private void AddTop(Control control)
    {
        DockPanel.SetDock(control, Avalonia.Controls.Dock.Top);
        Children.Add(control);
    }

    private static void Stack(DockPanel panel, Control control)
    {
        DockPanel.SetDock(control, Avalonia.Controls.Dock.Top);
        panel.Children.Add(control);
    }

    private ComboBox Combo(Action handler)
    {
        var box = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = T.FontSize,
            MinHeight = 30,
            Margin = new Thickness(0, 4),
        };
        box.SelectionChanged += (_, _) =>
        {
            if (_updating)
                return;
            handler();
            // Клавиши-стрелки снова листают шаги, а не варианты в списке.
            Dispatcher.UIThread.Post(() => _app.Canvas.Focus());
        };
        return box;
    }

    private static FlatButton StepControl(Panel row, string text, Action command, string tip)
    {
        var button = new FlatButton(text, command, padding: new Thickness(8, 4), tip: tip);
        row.Children.Add(button);
        return button;
    }

    private static Control Framed(PlainTable table) => new Border
    {
        BorderBrush = T.Border,
        BorderThickness = new Thickness(1),
        Background = T.White,
        Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = table,
        },
    };

    private void ShowDelay() => _delayLabel.Text = $"{_delay.Value:0.0} с".Replace(".", ",");

    // --- выбор алгоритма и вершин -----------------------------------------------

    private static AlgorithmKind KindOf(string key) => key switch
    {
        "dfs" => AlgorithmKind.Dfs,
        "dijkstra" => AlgorithmKind.Dijkstra,
        _ => AlgorithmKind.Bfs,
    };

    private void OnAlgorithm(string key)
    {
        Algorithm = KindOf(key);
        ApplyAlgorithm();
        _app.OnSetupChanged();
    }

    public void SetAlgorithm(AlgorithmKind kind)
    {
        if (kind == Algorithm)
            return;
        var key = AlgorithmOptions.First(o => KindOf(o.Key) == kind).Key;
        _switch.Set(key);
        OnAlgorithm(key);
    }

    private void ApplyAlgorithm()
    {
        _note.Text = Notes[Algorithm];
        var path = Algorithm == AlgorithmKind.Dijkstra;
        foreach (var widget in _targetRow)
            widget.IsVisible = path;
        foreach (var widget in _orderRow)
            widget.IsVisible = !path;
    }

    public void RefreshVertices(Graph graph)
    {
        var nodes = graph.OrderedNodes();
        _ids = nodes.Select(n => n.Id).ToList();
        var names = nodes.Select(n => n.Name).ToList();
        if (StartId is not { } start || !graph.Nodes.ContainsKey(start))
            StartId = _ids.Count > 0 ? _ids[0] : null;
        if (TargetId is { } target && !graph.Nodes.ContainsKey(target))
            TargetId = null;
        _updating = true;
        foreach (var (box, nodeId) in new[] { (_startBox, StartId), (_targetBox, TargetId) })
        {
            box.ItemsSource = names;
            box.SelectedIndex = nodeId is { } id ? _ids.IndexOf(id) : -1;
            box.IsEnabled = nodes.Count > 0;
        }
        _updating = false;
        _runButton.Enabled = nodes.Count > 0;
    }

    private int? Pick(ComboBox box)
    {
        var index = box.SelectedIndex;
        return index >= 0 && index < _ids.Count ? _ids[index] : null;
    }

    private void OnStart()
    {
        StartId = Pick(_startBox);
        _app.OnSetupChanged();
    }

    private void OnTarget()
    {
        TargetId = Pick(_targetBox);
        _app.OnSetupChanged();
    }

    private void OnOrder() => _app.OnSetupChanged();

    public void SetStart(int nodeId)
    {
        StartId = nodeId;
        _updating = true;
        _startBox.SelectedIndex = _ids.IndexOf(nodeId);
        _updating = false;
    }

    public void SetTarget(int nodeId)
    {
        TargetId = nodeId;
        _updating = true;
        _targetBox.SelectedIndex = _ids.IndexOf(nodeId);
        _updating = false;
    }

    // --- шаги -----------------------------------------------------------------

    private void ShowView(string key)
    {
        _viewSwitch.Set(key);
        _tableHost.IsVisible = key == "table";
        _logHost.IsVisible = key == "log";
        if (key == "log" && Run is not null)
            Dispatcher.UIThread.Post(() => _log.ScrollToRow(_app.StepIndex), DispatcherPriority.Background);
    }

    public void ShowRun(Run run)
    {
        Run = run;
        _title.Text = run.Title;
        _table.SetColumns(run.Headers.Select((header, i) => new TableColumn(
            header, ColumnWidths.GetValueOrDefault(header, 60), i == 0 ? TextAlignment.Left : TextAlignment.Center)).ToList());
        // Пробел шириной в цифру не нужен: номера шагов стоят в своём столбце, выровненные вправо.
        _log.SetRows(run.Steps.Select((step, i) => new TableRow([(i + 1).ToString(), step.Caption])).ToList());
        _structure.IsVisible = true;
        _viewSwitch.IsVisible = true;
        _views.IsVisible = true;
        ShowView(_viewSwitch.Value);
        foreach (var button in StepButtons())
            button.Enabled = true;
    }

    public void ShowStep(int index)
    {
        if (Run is null)
            return;
        var step = Run.Steps[index];
        var last = Run.Steps.Count - 1;
        _counter.Text = $"Шаг {index + 1} из {last + 1}";
        _caption.Text = step.Caption;
        _text.Text = step.Text;
        _structure.Text = step.Structure;

        var ids = _app.Graph.OrderedNodes().Select(n => n.Id).ToList();
        _table.SetRows(ids.Zip(step.Table, (id, row) => new TableRow(
            row, step.Nodes.TryGetValue(id, out var state) ? T.RowTint(state) : null)).ToList());

        _log.SelectedRow = index;
        _log.ScrollToRow(index);
        _firstButton.Enabled = index > 0;
        _prevButton.Enabled = index > 0;
        _nextButton.Enabled = index < last;
        _lastButton.Enabled = index < last;
    }

    public void ClearRun()
    {
        Run = null;
        _title.Text = "Ход алгоритма";
        _counter.Text = "";
        _caption.Text = "Пошаговая демонстрация";
        _text.Text = Placeholder;
        _structure.Text = "";
        _table.SetRows([]);
        _log.SetRows([]);
        _log.SelectedRow = null;
        _structure.IsVisible = false;
        _viewSwitch.IsVisible = false;
        _views.IsVisible = false;
        foreach (var button in StepButtons())
            button.Enabled = false;
        SetPlaying(false);
    }

    private IEnumerable<FlatButton> StepButtons() => [_firstButton, _prevButton, _playButton, _nextButton, _lastButton];

    public void SetPlaying(bool playing) => _playButton.Text = playing ? "Пауза" : "Авто";

    private void OnLogPressed(int row)
    {
        if (Run is null)
            return;
        _app.StopAutoplay();
        _app.ShowStep(row);
    }
}
