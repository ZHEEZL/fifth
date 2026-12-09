using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GraphLab.Core;

namespace GraphLab;

public enum EditMode { Select, AddNode, AddEdge, Delete }

public enum ItemKind { Node, Edge }

/// <summary>Вершина или ребро на холсте.</summary>
public readonly record struct Item(ItemKind Kind, int Id)
{
    public static Item Node(int id) => new(ItemKind.Node, id);
    public static Item Edge(int id) => new(ItemKind.Edge, id);
    public bool IsNode => Kind == ItemKind.Node;
}

/// <summary>Холст редактора: отрисовка графа и работа мышью.</summary>
public sealed class GraphCanvas : Panel
{
    public static readonly IReadOnlyDictionary<EditMode, string> Hints = new Dictionary<EditMode, string>
    {
        [EditMode.Select] = "Перетаскивайте вершины. Двойной щелчок: по вершине — имя, по ребру — вес, " +
                            "по пустому месту — новая вершина. Del — удалить выделенное.",
        [EditMode.AddNode] = "Щёлкните по пустому месту, чтобы поставить вершину",
        [EditMode.AddEdge] = "Протяните от одной вершины к другой или щёлкните по ним по очереди",
        [EditMode.Delete] = "Щёлкните по вершине или ребру, чтобы удалить их",
    };

    private static readonly Dictionary<EditMode, Cursor> Cursors = new()
    {
        [EditMode.Select] = Cursor.Default,
        [EditMode.AddNode] = new Cursor(StandardCursorType.Cross),
        [EditMode.AddEdge] = new Cursor(StandardCursorType.Cross),
        [EditMode.Delete] = new Cursor(StandardCursorType.No),
    };
    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    private const int CurveSamples = 18;
    // Где на ребре пробовать ставить подпись веса: от середины к концам.
    private static readonly double[] LabelPositions = [0.5, 0.42, 0.58, 0.34, 0.66, 0.27, 0.73, 0.2, 0.8];
    // Форма стрелки как у Tk: до «шейки», до хвостиков и ширина хвостиков.
    private const double ArrowNeck = 10, ArrowLength = 12, ArrowWidth = 4.5;

    private readonly MainWindow _app;
    private readonly Scene _scene;
    private readonly Canvas _overlay = new(); // поле правки имени или веса
    private Drag? _drag;
    private int? _edgeFrom;
    private Point? _pointer;
    private Editor? _editor;
    private Point _pressPoint;
    private Dictionary<int, Point> _labels = new();

    private sealed class Drag(int id, double dx, double dy)
    {
        public int Id { get; } = id;
        public double Dx { get; } = dx;
        public double Dy { get; } = dy;
        public bool Moved { get; set; }
    }

    private sealed record Editor(TextBox Box, Func<string, string?> Commit);

    /// <summary>Слой, на котором рисуется сам граф: у Panel метод Render переопределять нельзя.</summary>
    private sealed class Scene(GraphCanvas owner) : Control
    {
        public override void Render(DrawingContext context) => owner.RenderScene(context);
    }

    public GraphCanvas(MainWindow app)
    {
        _app = app;
        _scene = new Scene(this);
        Children.Add(_scene);
        Children.Add(_overlay);
        Background = T.Canvas;
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors[EditMode.Select];
    }

    public EditMode Mode { get; private set; } = EditMode.Select;
    public Item? Selected { get; set; }
    public Item? Hover { get; set; }
    public Step? Step { get; private set; }

    private Graph Graph => _app.Graph;

    // --- геометрия -----------------------------------------------------------

    private static Point At(Node node) => new(node.X, node.Y);

    private static double Hypot(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

    private static Point Bezier(Point p0, Point c, Point p2, double t)
    {
        double a = (1 - t) * (1 - t), b = 2 * (1 - t) * t, d = t * t;
        return new Point(a * p0.X + b * c.X + d * p2.X, a * p0.Y + b * c.Y + d * p2.Y);
    }

    private static Point Toward(Point from, Point to, double distance)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = Hypot(dx, dy);
        return length < 1e-6 ? from : new Point(from.X + dx / length * distance, from.Y + dy / length * distance);
    }

    private static double SegmentDistance(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        if (dx == 0 && dy == 0)
            return Hypot(p.X - a.X, p.Y - a.Y);
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
        return Hypot(p.X - (a.X + t * dx), p.Y - (a.Y + t * dy));
    }

    private static double PolylineDistance(Point p, IReadOnlyList<Point> points)
    {
        var best = double.PositiveInfinity;
        for (var i = 0; i < points.Count - 1; i++)
            best = Math.Min(best, SegmentDistance(p, points[i], points[i + 1]));
        return best;
    }

    private static bool BoxesOverlap(Rect a, Rect b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private static double BoxDistance(Rect box, Point p)
    {
        var dx = Math.Max(Math.Max(box.Left - p.X, 0), p.X - box.Right);
        var dy = Math.Max(Math.Max(box.Top - p.Y, 0), p.Y - box.Bottom);
        return Hypot(dx, dy);
    }

    private static FormattedText NodeText(string name, IBrush? brush = null) =>
        T.Text(name, T.BoldTypeface, T.FontSize, brush ?? T.Ink);

    private static FormattedText MonoText(string text, IBrush brush) =>
        T.Text(text, T.MonoTypeface, T.FontSizeSmall, brush);

    public double NodeRadius(Node node) => Math.Max(T.NodeR, NodeText(node.Name).Width / 2 + 9);

    private (Point Start, Point Control, Point End, bool Bent) EdgeCurve(Edge edge)
    {
        var a = Graph.Nodes[edge.U];
        var b = Graph.Nodes[edge.V];
        var pa = At(a);
        var pb = At(b);
        var dx = pb.X - pa.X;
        var dy = pb.Y - pa.Y;
        var length = Hypot(dx, dy);
        if (length == 0)
            length = 1;
        var bend = 0.0;
        if (Graph.Directed && Graph.FindEdge(edge.V, edge.U) is not null)
            bend = Math.Min(28, length * 0.3);
        var c = new Point((pa.X + pb.X) / 2 - dy / length * bend, (pa.Y + pb.Y) / 2 + dx / length * bend);
        var gap = Graph.Directed ? 2 : 0;
        var start = Toward(pa, c, NodeRadius(a));
        var end = Toward(pb, c, NodeRadius(b) + gap);
        var control = bend != 0 ? c : new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2);
        return (start, control, end, bend != 0);
    }

    private static Point CurvePoint((Point Start, Point Control, Point End, bool Bent) curve, double t) =>
        Bezier(curve.Start, curve.Control, curve.End, t);

    private List<Point> EdgePoints(Edge edge)
    {
        var curve = EdgeCurve(edge);
        if (!curve.Bent)
            return [curve.Start, curve.End];
        return Enumerable.Range(0, CurveSamples + 1).Select(i => CurvePoint(curve, (double)i / CurveSamples)).ToList();
    }

    public Point EdgeLabelPoint(Edge edge) =>
        _labels.TryGetValue(edge.Id, out var point) ? point : CurvePoint(EdgeCurve(edge), 0.5);

    /// <summary>
    /// Ставит подписи весов так, чтобы они не наезжали на другие подписи, линии и вершины.
    /// Подпись сначала пробуется в середине ребра, затем всё дальше от неё вдоль
    /// самого ребра, и остаётся там, где помех меньше всего.
    /// </summary>
    private Dictionary<int, Point> LayoutLabels()
    {
        var edges = Graph.OrderedEdges();
        var lines = edges.ToDictionary(e => e.Id, EdgePoints);
        var nodes = Graph.Nodes.Values.Select(n => (Point: At(n), R: NodeRadius(n))).ToList();
        var halfH = MonoText("0", T.Ink).Height / 2 + 2;
        const double gap = 4;
        var placed = new List<Rect>();
        var result = new Dictionary<int, Point>();
        foreach (var edge in edges)
        {
            var curve = EdgeCurve(edge);
            var halfW = MonoText(Numbers.Format(edge.Weight), T.Ink).Width / 2 + 6;
            var clearance = Math.Max(halfW, halfH) + 12;
            (double Score, Point Point, Rect Box)? best = null;
            for (var rank = 0; rank < LabelPositions.Length; rank++)
            {
                var p = CurvePoint(curve, LabelPositions[rank]);
                var box = new Rect(p.X - halfW - gap, p.Y - halfH - gap, 2 * (halfW + gap), 2 * (halfH + gap));
                double score = rank;
                score += 100 * placed.Count(other => BoxesOverlap(box, other));
                score += 100 * nodes.Count(n => BoxDistance(box, n.Point) < n.R);
                // Подпись у чужой линии читается как её вес.
                score += 20 * lines.Count(pair => pair.Key != edge.Id && PolylineDistance(p, pair.Value) < clearance);
                // Две подписи рядом путаются, какая к какому ребру.
                score += 10 * result.Values.Count(other => Hypot(p.X - other.X, p.Y - other.Y) < 60);
                if (best is null || score < best.Value.Score)
                    best = (score, p, box);
                if (score == 0)
                    break;
            }
            placed.Add(best!.Value.Box);
            result[edge.Id] = best.Value.Point;
        }
        return result;
    }

    public Item? HitTest(Point p)
    {
        foreach (var node in Graph.Nodes.Values.OrderByDescending(n => n.Id))
        {
            if (Hypot(node.X - p.X, node.Y - p.Y) <= NodeRadius(node) + 2)
                return Item.Node(node.Id);
        }
        (double Distance, int Id)? best = null;
        foreach (var edge in Graph.Edges.Values)
        {
            var label = EdgeLabelPoint(edge);
            var distance = Math.Abs(label.X - p.X) < 12 && Math.Abs(label.Y - p.Y) < 9
                ? 0
                : PolylineDistance(p, EdgePoints(edge));
            if (distance <= 7 && (best is null || distance < best.Value.Distance))
                best = (distance, edge.Id);
        }
        return best is { } hit ? Item.Edge(hit.Id) : null;
    }

    // --- отрисовка ------------------------------------------------------------

    public void Redraw()
    {
        _labels = Graph.Nodes.Count > 0 ? LayoutLabels() : new Dictionary<int, Point>();
        _scene.InvalidateVisual();
    }

    private void RenderScene(DrawingContext context)
    {
        DrawGrid(context);
        if (Graph.Nodes.Count == 0)
        {
            DrawEmptyState(context);
            return;
        }
        foreach (var edge in Graph.OrderedEdges())
            DrawEdge(context, edge);
        if (_edgeFrom is { } from && _pointer is { } pointer && Graph.Nodes.TryGetValue(from, out var source))
        {
            var start = Toward(At(source), pointer, NodeRadius(source));
            DrawLine(context, [start, pointer], T.Accent, 2, Graph.Directed);
        }
        var (startId, targetId) = _app.Endpoints();
        foreach (var node in Graph.Nodes.Values.OrderBy(n => n.Id))
            DrawNode(context, node, startId, targetId);
    }

    private void DrawGrid(DrawingContext context)
    {
        var pen = new Pen(T.Grid, 1);
        var (width, height) = (Bounds.Width, Bounds.Height);
        for (var x = T.GridStep; x < width; x += T.GridStep)
            context.DrawLine(pen, new Point(x + 0.5, 0), new Point(x + 0.5, height));
        for (var y = T.GridStep; y < height; y += T.GridStep)
            context.DrawLine(pen, new Point(0, y + 0.5), new Point(width, y + 0.5));
    }

    private void DrawEmptyState(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        DrawCentered(context, T.Text("Граф пока пуст", T.BoldTypeface, T.FontSizeTitle, T.InkSoft),
                     new Point(center.X, center.Y - 14));
        DrawCentered(context, T.Text("Дважды щёлкните по полю, чтобы поставить вершину, или откройте файл (Ctrl+O)",
                                     T.UiTypeface, T.FontSize, T.Muted), new Point(center.X, center.Y + 12));
    }

    private static Rect DrawCentered(DrawingContext context, FormattedText text, Point center)
    {
        var box = new Rect(center.X - text.Width / 2, center.Y - text.Height / 2, text.Width, text.Height);
        context.DrawText(text, box.TopLeft);
        return box;
    }

    /// <summary>Линия по точкам, со стрелкой на конце для орграфа.</summary>
    private static void DrawLine(DrawingContext context, List<Point> points, IBrush brush, double width, bool arrow)
    {
        if (points.Count < 2)
            return;
        var tip = points[^1];
        var line = points;
        if (arrow)
        {
            // Линия обрывается внутри наконечника, чтобы не торчать из его острия.
            var half = width / 2;
            var cover = ArrowNeck + half / (half + ArrowWidth) * (ArrowLength - ArrowNeck);
            line = TrimEnd(points, cover + half);
        }
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(line[0], false);
            foreach (var point in line.Skip(1))
                g.LineTo(point);
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
        if (!arrow)
            return;

        var back = points[^2];
        var dx = tip.X - back.X;
        var dy = tip.Y - back.Y;
        var length = Hypot(dx, dy);
        if (length < 1e-6)
            return;
        var (ux, uy) = (dx / length, dy / length);
        var (px, py) = (-uy, ux);
        var spread = width / 2 + ArrowWidth;
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(tip, true);
            g.LineTo(new Point(tip.X - ux * ArrowLength + px * spread, tip.Y - uy * ArrowLength + py * spread));
            g.LineTo(new Point(tip.X - ux * ArrowNeck, tip.Y - uy * ArrowNeck));
            g.LineTo(new Point(tip.X - ux * ArrowLength - px * spread, tip.Y - uy * ArrowLength - py * spread));
            g.EndFigure(true);
        }
        context.DrawGeometry(brush, null, head);
    }

    /// <summary>Укорачивает ломаную на заданную длину с конца.</summary>
    private static List<Point> TrimEnd(List<Point> points, double amount)
    {
        var result = new List<Point>(points);
        while (result.Count >= 2)
        {
            var last = result[^1];
            var prev = result[^2];
            var length = Hypot(last.X - prev.X, last.Y - prev.Y);
            if (length > amount)
            {
                result[^1] = Toward(last, prev, amount);
                return result;
            }
            amount -= length;
            result.RemoveAt(result.Count - 1);
        }
        return points.Take(1).Concat(points.Take(1)).ToList();
    }

    private void DrawEdge(DrawingContext context, Edge edge)
    {
        EdgeState? state = Step is not null && Step.Edges.TryGetValue(edge.Id, out var s) ? s : null;
        var selected = Selected == Item.Edge(edge.Id);
        var hovered = Hover == Item.Edge(edge.Id);
        IBrush color;
        double width;
        if (selected)
            (color, width) = (T.Accent, 3);
        else if (state is { } st)
            (color, width) = (T.EdgeColor(st), 3);
        else if (Step is not null)
            (color, width) = (T.EdgeDim, 2);
        else
            (color, width) = (hovered ? T.Ink : T.Edge, 2);
        DrawLine(context, EdgePoints(edge), color, width, Graph.Directed);

        var emphasized = selected || state is not null;
        var label = EdgeLabelPoint(edge);
        var text = MonoText(Numbers.Format(edge.Weight), emphasized ? color : T.InkSoft);
        const double pad = 4;
        var box = new Rect(label.X - text.Width / 2 - pad, label.Y - text.Height / 2,
                           text.Width + 2 * pad, text.Height);
        var radius = Math.Min(6, box.Height / 2);
        context.DrawRectangle(T.Canvas, emphasized ? new Pen(color, 1) : null, box, radius, radius);
        DrawCentered(context, text, label);
    }

    private void DrawNode(DrawingContext context, Node node, int? start, int? target)
    {
        var center = At(node);
        var r = NodeRadius(node);
        NodeState? state = Step is not null && Step.Nodes.TryGetValue(node.Id, out var s) ? s : null;
        var (fill, outline) = state is { } st ? T.NodeColors(st) : (T.NodeFill, T.NodeLine);
        if (Selected == Item.Node(node.Id))
            context.DrawEllipse(null, new Pen(T.Accent, 2), center, r + 5, r + 5);
        var width = Hover == Item.Node(node.Id) || _edgeFrom == node.Id ? 2.6 : 2;
        context.DrawEllipse(fill, new Pen(outline, width), center, r, r);
        DrawCentered(context, NodeText(node.Name), center);

        if (Step is not null && Step.Badges.TryGetValue(node.Id, out var badge) && badge.Length > 0)
            DrawBadge(context, new Point(center.X + r * 0.8, center.Y - r * 0.8), badge,
                      state is not null ? outline : T.EdgeDim);

        var marker = node.Id == start ? "старт" : node.Id == target ? "финиш" : null;
        if (marker is not null)
            DrawCentered(context, T.Text(marker, T.UiTypeface, T.FontSizeSmall, T.Accent),
                         new Point(center.X, center.Y + r + 12));
    }

    /// <summary>Пометка у вершины: номер посещения или метка расстояния.</summary>
    private static void DrawBadge(DrawingContext context, Point at, string text, IBrush line)
    {
        var quiet = text == "∞";
        var formatted = MonoText(text, quiet ? T.Muted : T.Ink);
        var half = Math.Max(formatted.Width / 2 + 4, formatted.Height / 2 + 1);
        var box = new Rect(at.X - half, at.Y - formatted.Height / 2 - 1, 2 * half, formatted.Height + 2);
        var radius = Math.Min(6, box.Height / 2);
        context.DrawRectangle(T.White, new Pen(line, 1), box, radius, radius);
        DrawCentered(context, formatted, at);
    }

    // --- состояние ------------------------------------------------------------

    public void SetMode(EditMode mode)
    {
        Mode = mode;
        CancelEdge();
        Cursor = Cursors[mode];
    }

    public void SetStep(Step? step)
    {
        Step = step;
        Redraw();
    }

    public void Select(Item? item)
    {
        Selected = item;
        Redraw();
        _app.OnSelection(item);
    }

    /// <summary>Сбрасывает выделение и незавершённые действия после смены графа.</summary>
    public void ResetInteraction()
    {
        CloseEditor();
        Selected = null;
        Hover = null;
        _drag = null;
        CancelEdge(redraw: false);
    }

    public void DeleteSelected()
    {
        if (Selected is { } item)
        {
            Selected = null;
            _app.DeleteItem(item);
        }
    }

    private void CancelEdge(bool redraw = true)
    {
        if (_edgeFrom is null)
            return;
        _edgeFrom = null;
        _pointer = null;
        if (redraw)
            Redraw();
        _app.ShowHint();
    }

    // --- мышь и клавиатура ----------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Source != _scene && e.Source != this)
            return; // щелчок по полю правки
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            OnContext(point.Position);
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed)
            return;
        e.Handled = true;
        if (e.ClickCount == 2)
            OnDouble(point.Position);
        else
            OnPress(point.Position);
    }

    private void OnPress(Point p)
    {
        if (_editor is not null)
            CommitEditor(silent: true);
        Focus();
        var hit = HitTest(p);
        _pressPoint = p;

        if (Mode == EditMode.AddEdge)
        {
            EdgePress(hit, p);
            return;
        }
        if (Mode == EditMode.Delete)
        {
            if (hit is { } target)
                _app.DeleteItem(target);
            return;
        }
        if (hit is { IsNode: true } nodeHit)
        {
            var node = Graph.Nodes[nodeHit.Id];
            _drag = new Drag(node.Id, node.X - p.X, node.Y - p.Y);
            Select(hit);
        }
        else if (hit is not null)
        {
            Select(hit);
        }
        else if (Mode == EditMode.AddNode)
        {
            var node = _app.AddNode(p.X, p.Y);
            Select(Item.Node(node.Id));
        }
        else
        {
            Select(null);
        }
    }

    private void EdgePress(Item? hit, Point p)
    {
        if (hit is not { IsNode: true } target)
        {
            CancelEdge();
            return;
        }
        if (_edgeFrom is null || _edgeFrom == target.Id)
        {
            _edgeFrom = target.Id;
            _pointer = p;
            Redraw();
            _app.ShowHint("Отпустите кнопку над второй вершиной или щёлкните по ней. Esc — отмена.");
        }
        else
        {
            var source = _edgeFrom.Value;
            CancelEdge();
            _app.AddEdge(source, target.Id);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed)
            OnDrag(point.Position);
        else
            OnMotion(point.Position);
    }

    private void OnDrag(Point p)
    {
        if (_drag is not null)
        {
            if (!_drag.Moved)
            {
                if (Hypot(p.X - _pressPoint.X, p.Y - _pressPoint.Y) < 3)
                    return;
                _app.Remember();
                _drag.Moved = true;
            }
            var node = Graph.Nodes[_drag.Id];
            var r = NodeRadius(node);
            var x = Math.Min(Math.Max(p.X + _drag.Dx, r + 2), Bounds.Width - r - 2);
            var y = Math.Min(Math.Max(p.Y + _drag.Dy, r + 2), Bounds.Height - r - 2);
            Graph.MoveNode(node.Id, x, y);
            Redraw();
        }
        else if (_edgeFrom is not null)
        {
            UpdatePointer(p);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left)
            return;
        var p = e.GetPosition(this);
        if (_drag is not null)
        {
            var moved = _drag.Moved;
            _drag = null;
            if (moved)
                _app.AfterMove();
            return;
        }
        if (Mode == EditMode.AddEdge && _edgeFrom is { } source)
        {
            var hit = HitTest(p);
            if (hit is { IsNode: true } target && target.Id != source)
            {
                CancelEdge();
                _app.AddEdge(source, target.Id);
            }
            else if (hit is null && Hypot(p.X - _pressPoint.X, p.Y - _pressPoint.Y) > 6)
            {
                CancelEdge();
            }
        }
    }

    private void OnDouble(Point p)
    {
        if (Mode is not (EditMode.Select or EditMode.AddNode))
            return;
        var hit = HitTest(p);
        if (hit is { IsNode: true } node)
        {
            EditNodeName(node.Id);
        }
        else if (hit is { } edge)
        {
            EditEdgeWeight(edge.Id);
        }
        else if (Mode == EditMode.Select)
        {
            var created = _app.AddNode(p.X, p.Y);
            Select(Item.Node(created.Id));
        }
    }

    private void OnMotion(Point p)
    {
        var hit = HitTest(p);
        if (_edgeFrom is not null)
        {
            Hover = hit is { IsNode: true } ? hit : null;
            UpdatePointer(p);
            return;
        }
        if (Mode == EditMode.AddEdge && hit is { IsNode: false })
            hit = null;
        if (hit == Hover)
            return;
        Hover = hit;
        if (Mode == EditMode.Select)
            Cursor = hit is { IsNode: true } ? MoveCursor : hit is not null ? HandCursor : Cursors[EditMode.Select];
        Redraw();
    }

    private void UpdatePointer(Point p)
    {
        _pointer = p;
        Redraw();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (Hover is not null)
        {
            Hover = null;
            Redraw();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Source != this || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift))
            return;
        EditMode? mode = e.Key switch
        {
            Key.D1 or Key.NumPad1 => EditMode.Select,
            Key.D2 or Key.NumPad2 => EditMode.AddNode,
            Key.D3 or Key.NumPad3 => EditMode.AddEdge,
            Key.D4 or Key.NumPad4 => EditMode.Delete,
            _ => null,
        };
        if (mode is { } chosen)
            _app.SetMode(chosen);
        else if (e.Key == Key.Delete)
            DeleteSelected();
        else if (e.Key == Key.Escape)
            OnEscape();
        else
            return;
        e.Handled = true;
    }

    private void OnEscape()
    {
        if (_edgeFrom is not null)
            CancelEdge();
        else if (Selected is not null)
            Select(null);
    }

    private void OnContext(Point p)
    {
        CancelEdge();
        var hit = HitTest(p);
        var menu = new ContextMenu { Placement = PlacementMode.Pointer, FontSize = T.FontSize };

        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        if (hit is { IsNode: true } node)
        {
            Select(hit);
            Add("Переименовать", () => EditNodeName(node.Id));
            Add("Сделать начальной", () => _app.SetStart(node.Id));
            Add("Сделать конечной (путь)", () => _app.SetTarget(node.Id));
            menu.Items.Add(new Separator());
            Add("Удалить вершину", () => _app.DeleteItem(node));
        }
        else if (hit is { } edge)
        {
            Select(hit);
            Add("Изменить вес", () => EditEdgeWeight(edge.Id));
            if (Graph.Directed)
                Add("Развернуть дугу", () => _app.ReverseEdge(edge.Id));
            menu.Items.Add(new Separator());
            Add("Удалить ребро", () => _app.DeleteItem(edge));
        }
        else
        {
            Add("Поставить вершину здесь", () => Select(Item.Node(_app.AddNode(p.X, p.Y).Id)));
        }
        menu.Open(this);
    }

    // --- правка прямо на холсте ----------------------------------------------

    public void EditNodeName(int nodeId)
    {
        if (Graph.Nodes.TryGetValue(nodeId, out var node))
            OpenEditor(At(node), node.Name, text => _app.RenameNode(nodeId, text));
    }

    public void EditEdgeWeight(int edgeId)
    {
        if (Graph.Edges.TryGetValue(edgeId, out var edge))
            OpenEditor(EdgeLabelPoint(edge), Numbers.Format(edge.Weight), text => _app.SetEdgeWeight(edgeId, text));
    }

    private void OpenEditor(Point at, string value, Func<string, string?> commit)
    {
        CloseEditor();
        var charWidth = T.Text("0", T.MonoTypeface, T.FontSize, T.Ink).Width;
        var box = new TextBox
        {
            Text = value,
            FontFamily = T.MonoFont,
            FontSize = T.FontSize,
            TextAlignment = TextAlignment.Center,
            Width = Math.Max(5, value.Length + 2) * charWidth + 12,
            Height = 28,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new Thickness(4, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(3),
            Background = T.White,
            Foreground = T.Ink,
        };
        PaintEditor(box, T.Accent);
        Canvas.SetLeft(box, at.X - box.Width / 2);
        Canvas.SetTop(box, at.Y - box.Height / 2);
        var editor = new Editor(box, commit);
        _editor = editor;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitEditor();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseEditor(refocus: true);
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) =>
        {
            if (_editor == editor)
                CommitEditor(silent: true);
        };
        _overlay.Children.Add(box);
        Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        });
    }

    private static void PaintEditor(TextBox box, IBrush color)
    {
        box.BorderBrush = color;
        // Тема Fluent перекрашивает рамку поля при наведении и фокусе: подменяем её цвета.
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = color;
        box.Resources["TextControlBackgroundFocused"] = T.White;
        box.Resources["TextControlBackgroundPointerOver"] = T.White;
    }

    private void CommitEditor(bool silent = false)
    {
        var editor = _editor;
        if (editor is null)
            return;
        var error = editor.Commit(editor.Box.Text ?? "");
        if (error is not null && !silent)
        {
            _app.ShowError(error);
            PaintEditor(editor.Box, T.Danger);
            editor.Box.Focus();
            return;
        }
        if (error is not null)
            _app.ShowError(error);
        CloseEditor(refocus: !silent);
    }

    public void CloseEditor(bool refocus = false)
    {
        var editor = _editor;
        _editor = null;
        if (editor is null)
            return;
        _overlay.Children.Remove(editor.Box);
        if (refocus)
            Focus();
    }
}
