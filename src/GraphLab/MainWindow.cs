using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GraphLab.Core;

namespace GraphLab;

/// <summary>Главное окно: меню, панель инструментов, холст, боковая панель и строка состояния.</summary>
public sealed class MainWindow : Window
{
    public const string AppName = "Редактор графов";
    private const int UndoLimit = 200;

    private static readonly FilePickerFileType JsonType = new("Граф (JSON)") { Patterns = ["*.json"] };
    private static readonly FilePickerFileType CsvType = new("Таблица CSV") { Patterns = ["*.csv"] };
    private static readonly FilePickerFileType[] OpenTypes =
    [
        new("Граф или матрица смежности") { Patterns = ["*.json", "*.csv"] },
        JsonType,
        new("Матрица смежности (CSV)") { Patterns = ["*.csv"] },
        new("Все файлы") { Patterns = ["*"] },
    ];

    private readonly List<GraphData> _undo = [];
    private readonly List<GraphData> _redo = [];
    private IDisposable? _autoplay;
    private IDisposable? _statusJob;
    private bool _closing;

    private readonly Segmented _modes;
    private readonly FlatCheckBox _directed;
    private readonly FlatButton _undoButton, _redoButton;
    private readonly TextBlock _status, _counts;

    public MainWindow()
    {
        Title = AppName;
        Width = 1280;
        Height = 820;
        MinWidth = 940;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = T.Bg;
        FontFamily = T.UiFont;
        FontSize = T.FontSize;

        var root = new DockPanel();
        Content = root;

        // --- меню ---
        var menu = BuildMenu();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);

        // --- панель инструментов ---
        var bar = new DockPanel { Background = T.Surface };
        var toolbar = new Border { Background = T.Surface, Padding = new Thickness(12, 8), Child = bar };
        AddEdge(root, toolbar, Dock.Top);
        AddEdge(root, T.Rule(), Dock.Top);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.Add(new FlatButton("По кругу", LayoutCircle, ButtonKind.Quiet));
        right.Children.Add(new FlatButton("Матрицы", ShowMatrices, tip: "Матрицы смежности и инцидентности — Ctrl+M"));
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        _modes = new Segmented([("select", "Выбор"), ("node", "Вершина"), ("edge", "Ребро"), ("delete", "Удаление")],
                               key => SetMode(ModeOf(key)));
        foreach (var (key, tip) in new[] { ("select", "Выбор и перемещение — 1"), ("node", "Новые вершины — 2"),
                                           ("edge", "Новые рёбра — 3"), ("delete", "Удаление — 4") })
            ToolTip.SetTip(_modes.Buttons[key], tip);
        left.Children.Add(_modes);
        _directed = new FlatCheckBox("Ориентированный", ToggleDirected) { Margin = new Thickness(12, 4, 0, 4) };
        left.Children.Add(_directed);
        var separator = T.Rule(vertical: true);
        separator.Margin = new Thickness(16, 0, 12, 0);
        left.Children.Add(separator);
        _undoButton = new FlatButton("Отменить", Undo, ButtonKind.Quiet, tip: "Ctrl+Z");
        _redoButton = new FlatButton("Повторить", Redo, ButtonKind.Quiet, tip: "Ctrl+Y") { Margin = new Thickness(4, 0, 0, 0) };
        left.Children.Add(_undoButton);
        left.Children.Add(_redoButton);
        bar.Children.Add(left);

        // --- строка состояния ---
        var statusBar = new DockPanel();
        _counts = T.Label("", T.FontSizeSmall, T.Muted);
        _counts.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(_counts, Dock.Right);
        statusBar.Children.Add(_counts);
        _status = T.Label("", T.FontSizeSmall, T.InkSoft);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        statusBar.Children.Add(_status);
        AddEdge(root, new Border { Background = T.Surface, Padding = new Thickness(12, 6), Child = statusBar }, Dock.Bottom);
        AddEdge(root, T.Rule(), Dock.Bottom);

        // --- холст и боковая панель ---
        // Разделитель — волосяная линия; за неё можно тянуть, меняя ширину панели.
        Canvas = new GraphCanvas(this);
        Sidebar = new Sidebar(this);
        var body = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star) { MinWidth = 420 },
                new ColumnDefinition(1, GridUnitType.Pixel),
                new ColumnDefinition(384, GridUnitType.Pixel) { MinWidth = 340 },
            },
        };
        body.Children.Add(Canvas);
        var line = T.Rule(vertical: true);
        Grid.SetColumn(line, 1);
        body.Children.Add(line);
        var splitter = new GridSplitter
        {
            Background = Brushes.Transparent,
            Margin = new Thickness(-3, 0),
            ResizeDirection = GridResizeDirection.Columns,
            ZIndex = 1,
        };
        Grid.SetColumn(splitter, 1);
        body.Children.Add(splitter);
        Grid.SetColumn(Sidebar, 2);
        body.Children.Add(Sidebar);
        root.Children.Add(body);

        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        Opened += (_, _) => FitToScreen();
        SetMode(EditMode.Select);
        Refresh();
    }

    public Graph Graph { get; private set; } = new();
    public GraphCanvas Canvas { get; }
    public Sidebar Sidebar { get; }
    public Run? Run { get; private set; }
    public int StepIndex { get; private set; }
    public MatrixWindow? MatrixWindow { get; set; }
    public string? FilePath { get; private set; }
    public string? SourceName { get; private set; }
    public bool Dirty { get; private set; }

    private static void AddEdge(DockPanel panel, Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        panel.Children.Add(control);
    }

    // --- построение окна ----------------------------------------------------------

    private Menu BuildMenu()
    {
        static MenuItem Item(string header, Action action, string? gesture = null)
        {
            var item = new MenuItem { Header = header };
            if (gesture is not null)
                item.InputGesture = KeyGesture.Parse(gesture);
            item.Click += (_, _) => action();
            return item;
        }

        static MenuItem Group(string header, params object[] items)
        {
            var group = new MenuItem { Header = header };
            foreach (var item in items)
                group.Items.Add(item);
            return group;
        }

        var menu = new Menu { Background = T.Surface, FontSize = T.FontSize };
        menu.Items.Add(Group("_Файл",
            Item("Новый граф", () => _ = NewGraph(), "Ctrl+N"),
            Item("Открыть…", () => _ = OpenFile(), "Ctrl+O"),
            Item("Сохранить", () => _ = Save(), "Ctrl+S"),
            Item("Сохранить как…", () => _ = SaveAs(), "Ctrl+Shift+S"),
            new Separator(),
            Item("Экспорт матрицы смежности (CSV)…", () => _ = ExportAdjacency()),
            Item("Экспорт матрицы инцидентности (CSV)…", () => _ = ExportIncidence()),
            new Separator(),
            Item("Выход", Close)));
        menu.Items.Add(Group("_Правка",
            Item("Отменить", Undo, "Ctrl+Z"),
            Item("Повторить", Redo, "Ctrl+Y"),
            new Separator(),
            Item("Удалить выделенное", () => Canvas.DeleteSelected(), "Delete"),
            Item("Расставить вершины по кругу", LayoutCircle),
            Item("Очистить граф", () => _ = ClearGraph())));
        menu.Items.Add(Group("_Вид",
            Item("Матрицы смежности и инцидентности", ShowMatrices, "Ctrl+M")));
        menu.Items.Add(Group("_Алгоритм",
            Item("Запустить", () => RunAlgorithm(), "F5"),
            Item("Следующий шаг", NextStep, "Right"),
            Item("Предыдущий шаг", PrevStep, "Left"),
            Item("Автопоказ", ToggleAutoplay, "Space"),
            Item("Сбросить", ClearRun)));
        return menu;
    }

    private void FitToScreen()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen)
            return;
        var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
        Width = Math.Min(Width, area.Width * 0.9);
        Height = Math.Min(Height, area.Height * 0.85);
    }

    private static bool Typing(object? source) =>
        source is TextBox or ComboBox or ComboBoxItem ||
        (source as Visual)?.FindAncestorOfType<TextBox>() is not null;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var typing = Typing(e.Source);
        var modifiers = e.KeyModifiers;
        if (modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta))
        {
            // Физическая клавиша не зависит от раскладки: Ctrl+Z работает и в русской.
            var shift = modifiers.HasFlag(KeyModifiers.Shift);
            Action? action = e.PhysicalKey switch
            {
                PhysicalKey.N => () => _ = NewGraph(),
                PhysicalKey.O => () => _ = OpenFile(),
                PhysicalKey.S => shift ? () => _ = SaveAs() : () => _ = Save(),
                PhysicalKey.Z when !typing => shift ? Redo : Undo,
                PhysicalKey.Y when !typing => Redo,
                PhysicalKey.M => ShowMatrices,
                _ => null,
            };
            if (action is not null)
            {
                action();
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.F5)
        {
            RunAlgorithm();
            e.Handled = true;
            return;
        }
        if (typing || modifiers != KeyModifiers.None)
            return;
        Action? step = e.Key switch
        {
            Key.Right => NextStep,
            Key.Left => PrevStep,
            Key.Home => FirstStep,
            Key.End => LastStep,
            Key.Space => ToggleAutoplay,
            _ => null,
        };
        if (step is not null)
        {
            step();
            e.Handled = true;
        }
    }

    // --- общее состояние --------------------------------------------------------

    /// <summary>Форма слова для числа: 1 вершина, 2 вершины, 5 вершин.</summary>
    public static string Plural(int count, string one, string few, string many)
    {
        if (count % 10 == 1 && count % 100 != 11)
            return one;
        if (count % 10 is >= 2 and <= 4 && count % 100 is not (>= 12 and <= 14))
            return few;
        return many;
    }

    public void Refresh()
    {
        _directed.IsChecked = Graph.Directed;
        Sidebar.RefreshVertices(Graph);
        Canvas.Redraw();
        _undoButton.Enabled = _undo.Count > 0;
        _redoButton.Enabled = _redo.Count > 0;
        var kind = Graph.Directed ? "ориентированный" : "неориентированный";
        int nodes = Graph.Nodes.Count, edges = Graph.Edges.Count;
        var edgeWord = Graph.Directed ? Plural(edges, "дуга", "дуги", "дуг") : Plural(edges, "ребро", "ребра", "рёбер");
        _counts.Text = $"{nodes} {Plural(nodes, "вершина", "вершины", "вершин")}  ·  {edges} {edgeWord}  ·  {kind}";
        var name = FilePath is not null ? Path.GetFileName(FilePath) : SourceName ?? "Новый граф";
        Title = $"{(Dirty ? "• " : "")}{name} — {AppName}";
        MatrixWindow?.Refresh();
    }

    private static EditMode ModeOf(string key) => key switch
    {
        "node" => EditMode.AddNode,
        "edge" => EditMode.AddEdge,
        "delete" => EditMode.Delete,
        _ => EditMode.Select,
    };

    public void SetMode(EditMode mode)
    {
        _modes.Set(mode switch
        {
            EditMode.AddNode => "node",
            EditMode.AddEdge => "edge",
            EditMode.Delete => "delete",
            _ => "select",
        });
        Canvas.SetMode(mode);
        ShowHint();
    }

    public void ShowHint(string? text = null)
    {
        CancelStatus();
        _status.Text = text ?? GraphCanvas.Hints[Canvas.Mode];
        _status.Foreground = T.InkSoft;
    }

    public void ShowStatus(string text, bool error = false)
    {
        CancelStatus();
        _status.Text = text;
        _status.Foreground = error ? T.Danger : T.Ink;
        _statusJob = DispatcherTimer.RunOnce(() => ShowHint(), TimeSpan.FromMilliseconds(error ? 5000 : 3500));
    }

    public void ShowError(string text) => ShowStatus(text, error: true);

    private void CancelStatus()
    {
        _statusJob?.Dispose();
        _statusJob = null;
    }

    public void OnSelection(Item? item)
    {
        if (item is null)
        {
            ShowHint();
        }
        else if (item.Value.IsNode)
        {
            var node = Graph.Nodes[item.Value.Id];
            ShowHint($"Вершина {node.Name}, степень {Graph.Degree(node.Id)}. " +
                     "Двойной щелчок — переименовать, Del — удалить.");
        }
        else
        {
            var edge = Graph.Edges[item.Value.Id];
            ShowHint($"Ребро {Graph.EdgeText(edge)}, вес {Numbers.Format(edge.Weight)}. " +
                     "Двойной щелчок — изменить вес, Del — удалить.");
        }
    }

    public (int? Start, int? Target) Endpoints()
    {
        if (Run is not null)
            return (Run.Start, Run.Target);
        var target = Sidebar.Algorithm == AlgorithmKind.Dijkstra ? Sidebar.TargetId : null;
        return (Sidebar.StartId, target);
    }

    // --- изменения графа ----------------------------------------------------------

    private void PushUndo(GraphData snapshot)
    {
        _undo.Add(snapshot);
        if (_undo.Count > UndoLimit)
            _undo.RemoveRange(0, _undo.Count - UndoLimit);
        _redo.Clear();
    }

    public void Remember() => PushUndo(Graph.ToData());

    /// <summary>Меняет граф с записью в историю. Возвращает текст ошибки или null.</summary>
    public string? TryChange(Action action, bool keepRun = false)
    {
        var before = Graph.ToData();
        try
        {
            action();
        }
        catch (GraphError exc)
        {
            return exc.Message;
        }
        PushUndo(before);
        Changed(keepRun);
        return null;
    }

    public bool Change(Action action, bool keepRun = false)
    {
        var error = TryChange(action, keepRun);
        if (error is not null)
            ShowError(error);
        return error is null;
    }

    private void Changed(bool keepRun = false)
    {
        Dirty = true;
        if (!keepRun)
            ClearRun();
        Refresh();
    }

    public void AfterMove() => Changed(keepRun: true);

    public Node AddNode(double x, double y)
    {
        Remember();
        var node = Graph.AddNode(x, y);
        Changed();
        return node;
    }

    public void AddEdge(int u, int v)
    {
        Edge? created = null;
        if (!Change(() => created = Graph.AddEdge(u, v)))
            return;
        Canvas.Select(Item.Edge(created!.Id));
        Canvas.EditEdgeWeight(created.Id);
        ShowHint("Введите вес и нажмите Enter. Esc — оставить вес 1.");
    }

    public string? RenameNode(int nodeId, string text)
    {
        if (!Graph.Nodes.TryGetValue(nodeId, out var node) || node.Name == text.Trim())
            return null;
        return TryChange(() => Graph.RenameNode(nodeId, text));
    }

    public string? SetEdgeWeight(int edgeId, string text)
    {
        if (!Graph.Edges.TryGetValue(edgeId, out var edge))
            return null;
        double weight;
        try
        {
            weight = Graph.ParseWeight(text);
        }
        catch (GraphError exc)
        {
            return exc.Message;
        }
        return weight == edge.Weight ? null : TryChange(() => Graph.SetWeight(edgeId, weight));
    }

    public void ReverseEdge(int edgeId) => Change(() => Graph.ReverseEdge(edgeId));

    public void DeleteItem(Item item)
    {
        Canvas.Selected = null;
        Canvas.Hover = null;
        if (item.IsNode && Graph.Nodes.ContainsKey(item.Id))
            Change(() => Graph.RemoveNode(item.Id));
        else if (!item.IsNode && Graph.Edges.ContainsKey(item.Id))
            Change(() => Graph.RemoveEdge(item.Id));
    }

    public string? SetMatrixCell(int source, int target, string text)
    {
        var cleaned = text.Trim().ToLowerInvariant().Replace(",", ".");
        var edge = Graph.FindEdge(source, target);
        if (FileIO.NoEdge.Contains(cleaned) || cleaned is "0.0" or "0.")
            return edge is null ? null : TryChange(() => Graph.RemoveEdge(edge.Id));
        if (source == target)
            return "Петли не поддерживаются";
        double weight;
        try
        {
            weight = Graph.ParseWeight(text);
        }
        catch (GraphError exc)
        {
            return exc.Message;
        }
        return edge is not null
            ? TryChange(() => Graph.SetWeight(edge.Id, weight))
            : TryChange(() => Graph.AddEdge(source, target, weight));
    }

    private void ToggleDirected()
    {
        var directed = _directed.IsChecked;
        var merged = 0;
        if (Change(() => merged = Graph.SetDirected(directed)) && merged > 0)
            ShowStatus($"Встречные дуги слиты в рёбра: {merged}. У каждого оставлен меньший вес.");
    }

    private static double CircleRadius(double width, double height) => Math.Max(60, Math.Min(width, height) / 2 - 70);

    private void LayoutCircle()
    {
        if (Graph.Nodes.Count == 0)
            return;
        var (width, height) = (Canvas.Bounds.Width, Canvas.Bounds.Height);
        Change(() => Graph.LayoutCircle(width / 2, height / 2, CircleRadius(width, height)), keepRun: true);
    }

    private async Task ClearGraph()
    {
        if (Graph.Nodes.Count == 0 || !await Dialogs.AskYesNo(this, "Удалить все вершины и рёбра?"))
            return;
        var directed = Graph.Directed;
        Change(() => Graph.Clear(directed));
    }

    private void ReplaceGraph(GraphData data)
    {
        Canvas.ResetInteraction();
        Graph = Graph.FromData(data);
        Dirty = true;
        ClearRun();
        Refresh();
    }

    public void Undo()
    {
        if (_undo.Count == 0)
        {
            ShowStatus("Отменять нечего");
            return;
        }
        _redo.Add(Graph.ToData());
        var data = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        ReplaceGraph(data);
    }

    public void Redo()
    {
        if (_redo.Count == 0)
        {
            ShowStatus("Повторять нечего");
            return;
        }
        _undo.Add(Graph.ToData());
        var data = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        ReplaceGraph(data);
    }

    // --- файлы ----------------------------------------------------------------

    private void Load(Graph graph, string? path, string? sourceName)
    {
        Canvas.ResetInteraction();
        Graph = graph;
        FilePath = path;
        SourceName = sourceName;
        Dirty = false;
        _undo.Clear();
        _redo.Clear();
        ClearRun();
        Sidebar.StartId = Sidebar.TargetId = null;
        Refresh();
    }

    private async Task<bool> ConfirmDiscard()
    {
        if (!Dirty || Graph.Nodes.Count == 0)
            return true;
        var answer = await Dialogs.AskYesNoCancel(this, "Сохранить изменения в текущем графе?");
        if (answer is null)
            return false;
        return answer.Value ? await Save() : true;
    }

    public async Task NewGraph()
    {
        if (await ConfirmDiscard())
            Load(new Graph(), null, null);
    }

    public async Task OpenFile(string? path = null)
    {
        if (!await ConfirmDiscard())
            return;
        if (path is null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Открыть граф",
                AllowMultiple = false,
                FileTypeFilter = OpenTypes,
            });
            path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                var graph = FileIO.ImportAdjacencyCsv(path);
                var width = Math.Max(Canvas.Bounds.Width, 600);
                var height = Math.Max(Canvas.Bounds.Height, 500);
                graph.LayoutCircle(width / 2, height / 2, CircleRadius(width, height));
                Load(graph, null, Path.GetFileName(path));
            }
            else
            {
                Load(FileIO.LoadJson(path), path, null);
            }
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException or GraphError)
        {
            await Dialogs.Error(this, $"Не удалось открыть файл.\n\n{exc.Message}");
            return;
        }
        ShowStatus($"Открыт файл {Path.GetFileName(path)}");
    }

    public async Task<bool> Save()
    {
        if (FilePath is null)
            return await SaveAs();
        try
        {
            FileIO.SaveJson(Graph, FilePath);
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Error(this, $"Не удалось сохранить файл.\n\n{exc.Message}");
            return false;
        }
        Dirty = false;
        Refresh();
        ShowStatus($"Сохранено: {Path.GetFileName(FilePath)}");
        return true;
    }

    private string Stem() => Path.GetFileNameWithoutExtension(SourceName ?? Path.GetFileName(FilePath ?? "граф"));

    private async Task<string?> AskSavePath(Window owner, string title, string fileName, FilePickerFileType type, string extension)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = fileName,
            DefaultExtension = extension,
            FileTypeChoices = [type],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<bool> SaveAs()
    {
        var path = await AskSavePath(this, "Сохранить граф", $"{Stem()}.json", JsonType, "json");
        if (path is null)
            return false;
        FilePath = path;
        SourceName = null;
        return await Save();
    }

    private async Task Export(Action<Graph, string> writer, string title, string suffix, Window? owner)
    {
        owner ??= this;
        var path = await AskSavePath(owner, title, $"{Stem()}-{suffix}.csv", CsvType, "csv");
        if (path is null)
            return;
        try
        {
            writer(Graph, path);
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Error(owner, $"Не удалось сохранить файл.\n\n{exc.Message}");
            return;
        }
        ShowStatus($"Матрица сохранена: {Path.GetFileName(path)}");
    }

    public Task ExportAdjacency(Window? owner = null) =>
        Export(FileIO.ExportAdjacencyCsv, "Экспорт матрицы смежности", "смежность", owner);

    public Task ExportIncidence(Window? owner = null) =>
        Export(FileIO.ExportIncidenceCsv, "Экспорт матрицы инцидентности", "инцидентность", owner);

    public void ShowMatrices()
    {
        if (MatrixWindow is null)
        {
            MatrixWindow = new MatrixWindow(this);
            MatrixWindow.Show(this);
        }
        else
        {
            MatrixWindow.Activate();
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing)
            return;
        e.Cancel = true;
        _ = QuitAsync();
    }

    private async Task QuitAsync()
    {
        if (!await ConfirmDiscard())
            return;
        _closing = true;
        Close();
    }

    // --- алгоритмы --------------------------------------------------------------

    public void OnSetupChanged()
    {
        ClearRun();
        Canvas.Redraw();
    }

    public void SetStart(int nodeId)
    {
        Sidebar.SetStart(nodeId);
        OnSetupChanged();
    }

    public void SetTarget(int nodeId)
    {
        Sidebar.SetAlgorithm(AlgorithmKind.Dijkstra);
        Sidebar.SetTarget(nodeId);
        OnSetupChanged();
    }

    public void RunAlgorithm()
    {
        if (Graph.Nodes.Count == 0)
        {
            ShowError("Сначала поставьте хотя бы одну вершину");
            return;
        }
        Run run;
        try
        {
            run = Sidebar.Algorithm switch
            {
                AlgorithmKind.Bfs => Algorithms.Bfs(Graph, Sidebar.StartId, Sidebar.Order),
                AlgorithmKind.Dfs => Algorithms.Dfs(Graph, Sidebar.StartId, Sidebar.Order),
                _ => Algorithms.Dijkstra(Graph, Sidebar.StartId, Sidebar.TargetId),
            };
        }
        catch (GraphError exc)
        {
            ShowError(exc.Message);
            return;
        }
        StopAutoplay();
        Canvas.ResetInteraction();
        Run = run;
        Sidebar.ShowRun(run);
        ShowStep(0);
        Canvas.Focus();
    }

    public void ShowStep(int index)
    {
        if (Run is null)
            return;
        StepIndex = Math.Clamp(index, 0, Run.Steps.Count - 1);
        Canvas.SetStep(Run.Steps[StepIndex]);
        Sidebar.ShowStep(StepIndex);
    }

    public void NextStep()
    {
        if (Run is null)
        {
            RunAlgorithm();
            return;
        }
        StopAutoplay();
        ShowStep(StepIndex + 1);
    }

    public void PrevStep()
    {
        StopAutoplay();
        ShowStep(StepIndex - 1);
    }

    public void FirstStep()
    {
        StopAutoplay();
        ShowStep(0);
    }

    public void LastStep()
    {
        if (Run is null)
            return;
        StopAutoplay();
        ShowStep(Run.Steps.Count - 1);
    }

    public void ToggleAutoplay()
    {
        if (_autoplay is not null)
        {
            StopAutoplay();
            return;
        }
        if (Run is null)
        {
            RunAlgorithm();
            if (Run is null)
                return;
        }
        else if (StepIndex >= Run.Steps.Count - 1)
        {
            ShowStep(0);
        }
        Sidebar.SetPlaying(true);
        ScheduleTick();
    }

    private void ScheduleTick() =>
        _autoplay = DispatcherTimer.RunOnce(AutoplayTick, TimeSpan.FromMilliseconds(Sidebar.DelayMs));

    private void AutoplayTick()
    {
        _autoplay = null;
        if (Run is null || StepIndex >= Run.Steps.Count - 1)
        {
            StopAutoplay();
            return;
        }
        ShowStep(StepIndex + 1);
        if (StepIndex >= Run.Steps.Count - 1)
            StopAutoplay();
        else
            ScheduleTick();
    }

    public void StopAutoplay()
    {
        _autoplay?.Dispose();
        _autoplay = null;
        Sidebar.SetPlaying(false);
    }

    public void ClearRun()
    {
        StopAutoplay();
        Run = null;
        Canvas.SetStep(null);
        Sidebar.ClearRun();
    }
}
