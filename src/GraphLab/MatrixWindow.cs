using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GraphLab.Core;

namespace GraphLab;

/// <summary>Окно с матрицами смежности и инцидентности.</summary>
public sealed class MatrixWindow : Window
{
    private const string AdjacencyNote = "Двойной щелчок по ячейке меняет вес ребра. Пустое значение или 0 — ребра нет.";

    private readonly MainWindow _app;
    private readonly TabControl _tabs;
    private readonly PlainTable _adjacency, _incidence;
    private readonly Canvas _overlay;
    private readonly TextBlock _note;
    private List<int> _rowIds = [];
    private TextBox? _editor;

    public MatrixWindow(MainWindow app)
    {
        _app = app;
        Title = "Матрицы графа";
        Width = 760;
        Height = 480;
        MinWidth = 420;
        MinHeight = 260;
        Background = T.Bg;
        FontFamily = T.UiFont;
        FontSize = T.FontSize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _adjacency = new PlainTable();
        _incidence = new PlainTable();
        _overlay = new Canvas();
        _adjacency.CellDoubleClicked += EditCell;

        _tabs = new TabControl { Padding = new Thickness(0) };
        _tabs.Items.Add(Tab("Матрица смежности", _adjacency, _overlay));
        _tabs.Items.Add(Tab("Матрица инцидентности", _incidence, null));
        _tabs.SelectionChanged += (_, _) => UpdateNote();

        var bottom = new DockPanel { Margin = new Thickness(16, 12) };
        var export = new FlatButton("Сохранить в CSV…", () => _ = Export());
        DockPanel.SetDock(export, Dock.Right);
        bottom.Children.Add(export);
        _note = T.Label("", T.FontSizeSmall, T.Muted, wrap: true);
        _note.Margin = new Thickness(0, 0, 12, 0);
        bottom.Children.Add(_note);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(_tabs);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled)
                Close();
        };
        Closed += (_, _) => _app.MatrixWindow = null;
        Refresh();
    }

    private static TabItem Tab(string title, PlainTable table, Canvas? overlay)
    {
        var content = new Panel { Children = { table } };
        if (overlay is not null)
            content.Children.Add(overlay);
        return new TabItem
        {
            Header = title,
            FontSize = T.FontSize,
            Padding = new Thickness(16, 8),
            MinHeight = 0,
            Content = new Border
            {
                Background = T.Surface,
                Padding = new Thickness(12),
                Child = new Border
                {
                    BorderBrush = T.Border,
                    BorderThickness = new Thickness(1),
                    Background = T.White,
                    Child = new ScrollViewer
                    {
                        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        Content = content,
                    },
                },
            },
        };
    }

    private static void Fill(PlainTable table, IReadOnlyList<string> headers, List<List<string>> rows)
    {
        var columns = new List<TableColumn> { new("", 72, TextAlignment.Left) };
        foreach (var header in headers)
        {
            var width = Math.Max(56, T.Text(header, T.UiTypeface, T.FontSizeSmall, T.Ink).Width + 16);
            columns.Add(new TableColumn(header, width));
        }
        table.SetColumns(columns);
        table.SetRows(rows.Select((row, i) => new TableRow(row, i % 2 == 1 ? T.Surface : null)).ToList());
    }

    public void Refresh()
    {
        CloseEditor();
        var graph = _app.Graph;
        // Те же строки, что уходят в CSV, но с точкой в дробях, как на холсте.
        var (nodes, matrix) = graph.AdjacencyMatrix();
        _rowIds = nodes.Select(n => n.Id).ToList();
        var adjacency = nodes.Select((node, i) => new List<string> { node.Name }
            .Concat(Enumerable.Range(0, nodes.Count).Select(j => matrix[i, j] is { } w ? Numbers.Format(w) : "0"))
            .ToList()).ToList();
        Fill(_adjacency, nodes.Select(n => n.Name).ToList(), adjacency);

        var incidence = FileIO.IncidenceRows(graph);
        Fill(_incidence, incidence[0].Skip(1).ToList(), incidence.Skip(1).ToList());
        UpdateNote();
    }

    private void UpdateNote(string? error = null)
    {
        if (error is not null)
        {
            _note.Text = error;
            _note.Foreground = T.Danger;
            return;
        }
        _note.Foreground = T.Muted;
        if (_tabs.SelectedIndex <= 0)
            _note.Text = AdjacencyNote;
        else if (_app.Graph.Directed)
            _note.Text = "1 — дуга выходит из вершины, −1 — входит в неё, 0 — не инцидентна";
        else
            _note.Text = "1 — вершина является концом ребра, 0 — нет";
    }

    private Task Export() => _tabs.SelectedIndex <= 0 ? _app.ExportAdjacency(this) : _app.ExportIncidence(this);

    private void EditCell(int row, int column)
    {
        if (column <= 0 || row >= _rowIds.Count || column - 1 >= _rowIds.Count)
            return;
        CloseEditor();
        var rect = _adjacency.CellRect(row, column);
        var (source, target) = (_rowIds[row], _rowIds[column - 1]);
        var value = _app.Graph.FindEdge(source, target)?.Weight is { } w ? Numbers.Format(w) : "";
        var entry = new TextBox
        {
            Text = value,
            FontSize = T.FontSizeSmall,
            TextAlignment = TextAlignment.Center,
            Width = rect.Width,
            Height = rect.Height,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new Thickness(2, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(0),
            BorderBrush = T.Accent,
            Background = T.White,
        };
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            entry.Resources[key] = T.Accent;
        Canvas.SetLeft(entry, rect.X);
        Canvas.SetTop(entry, rect.Y);
        _overlay.Children.Add(entry);
        _editor = entry;

        void Commit()
        {
            if (_editor != entry)
                return;
            var error = _app.SetMatrixCell(source, target, entry.Text ?? "");
            CloseEditor();
            if (error is not null)
                UpdateNote(error);
        }

        entry.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                Commit();
            else if (e.Key == Key.Escape)
                CloseEditor();
            else
                return;
            e.Handled = true;
        };
        entry.LostFocus += (_, _) => Commit();
        Dispatcher.UIThread.Post(() =>
        {
            entry.Focus();
            entry.SelectAll();
        });
    }

    private void CloseEditor()
    {
        var entry = _editor;
        _editor = null;
        if (entry is not null)
            _overlay.Children.Remove(entry);
    }
}
