using System.Text.RegularExpressions;

namespace GraphLab.Core;

/// <summary>Ошибка операции над графом. Текст показывается пользователю как есть.</summary>
public class GraphError(string message) : Exception(message);

public sealed class Node(int id, string name, double x, double y)
{
    public int Id { get; } = id;
    public string Name { get; set; } = name;
    public double X { get; set; } = x;
    public double Y { get; set; } = y;
}

public sealed class Edge(int id, int u, int v, double weight)
{
    public int Id { get; } = id;
    public int U { get; set; } = u;
    public int V { get; set; } = v;
    public double Weight { get; set; } = weight;
}

/// <summary>Снимок графа: формат файла и запись в истории отмены.</summary>
public sealed record GraphData(bool Directed, IReadOnlyList<NodeData> Nodes, IReadOnlyList<EdgeData> Edges);

public sealed record NodeData(int Id, string Name, double X, double Y);

public sealed record EdgeData(int From, int To, double Weight);

/// <summary>Сравнение имён, при котором A2 идёт раньше A10.</summary>
public sealed partial class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    [GeneratedRegex("([0-9]+)")]
    private static partial Regex Digits();

    public int Compare(string? a, string? b)
    {
        var left = Digits().Split(a ?? "");
        var right = Digits().Split(b ?? "");
        // Split с группой чередует текст и числа: чётные части — текст, нечётные — числа.
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            int result;
            if (i % 2 == 1)
            {
                var x = left[i].TrimStart('0');
                var y = right[i].TrimStart('0');
                result = x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
            }
            else
            {
                result = string.CompareOrdinal(left[i].ToLowerInvariant(), right[i].ToLowerInvariant());
            }
            if (result != 0)
                return result;
        }
        var byLength = left.Length.CompareTo(right.Length);
        return byLength != 0 ? byLength : string.CompareOrdinal(a, b);
    }
}

public sealed class Graph
{
    public const int MaxNameLength = 12;

    private int _nextNodeId = 1;
    private int _nextEdgeId = 1;

    public Graph(bool directed = false) => Directed = directed;

    public bool Directed { get; private set; }
    public Dictionary<int, Node> Nodes { get; } = new();
    public Dictionary<int, Edge> Edges { get; } = new();

    public static double CheckWeight(double value)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new GraphError("Вес ребра должен быть положительным числом");
        return value;
    }

    public static double ParseWeight(string text)
    {
        var cleaned = text.Trim().Replace(",", ".");
        if (cleaned.Length == 0)
            throw new GraphError("Введите вес ребра");
        if (!Numbers.TryParse(cleaned, out var value))
            throw new GraphError($"«{text.Trim()}» — не число");
        return CheckWeight(value);
    }

    // --- вершины ---------------------------------------------------------

    public Node AddNode(double x, double y, string? name = null)
    {
        name = name is null ? FreeName() : ValidName(name);
        var node = new Node(_nextNodeId++, name, x, y);
        Nodes[node.Id] = node;
        return node;
    }

    public void RenameNode(int nodeId, string name) => Nodes[nodeId].Name = ValidName(name, nodeId);

    public void MoveNode(int nodeId, double x, double y)
    {
        var node = Nodes[nodeId];
        node.X = x;
        node.Y = y;
    }

    public void RemoveNode(int nodeId)
    {
        Nodes.Remove(nodeId);
        foreach (var edge in Edges.Values.Where(e => e.U == nodeId || e.V == nodeId).ToList())
            Edges.Remove(edge.Id);
    }

    public Node? NodeByName(string name) => Nodes.Values.FirstOrDefault(n => n.Name == name);

    public string FreeName()
    {
        var used = Nodes.Values.Select(n => n.Name).ToHashSet();
        for (var suffix = 0; ; suffix++)
        {
            for (var letter = 'A'; letter <= 'Z'; letter++)
            {
                var name = suffix == 0 ? letter.ToString() : $"{letter}{suffix}";
                if (!used.Contains(name))
                    return name;
            }
        }
    }

    public int Degree(int nodeId) =>
        Edges.Values.Sum(e => (e.U == nodeId ? 1 : 0) + (e.V == nodeId ? 1 : 0));

    private string ValidName(string name, int? exclude = null)
    {
        name = name.Trim();
        if (name.Length == 0)
            throw new GraphError("Имя вершины не может быть пустым");
        if (name.Length > MaxNameLength)
            throw new GraphError($"Имя вершины — не длиннее {MaxNameLength} символов");
        if (Nodes.Values.Any(n => n.Name == name && n.Id != exclude))
            throw new GraphError($"Вершина «{name}» уже есть");
        return name;
    }

    // --- рёбра -----------------------------------------------------------

    public Edge? FindEdge(int u, int v)
    {
        foreach (var edge in Edges.Values)
        {
            if (edge.U == u && edge.V == v)
                return edge;
            if (!Directed && edge.U == v && edge.V == u)
                return edge;
        }
        return null;
    }

    public Edge AddEdge(int u, int v, double weight = 1.0)
    {
        if (!Nodes.ContainsKey(u) || !Nodes.ContainsKey(v))
            throw new GraphError("Такой вершины нет");
        if (u == v)
            throw new GraphError("Петли не поддерживаются — соедините две разные вершины");
        if (FindEdge(u, v) is not null)
            throw new GraphError($"Ребро {ArcText(u, v)} уже есть");
        var edge = new Edge(_nextEdgeId, u, v, CheckWeight(weight));
        _nextEdgeId++;
        Edges[edge.Id] = edge;
        return edge;
    }

    public void SetWeight(int edgeId, double weight) => Edges[edgeId].Weight = CheckWeight(weight);

    public void RemoveEdge(int edgeId) => Edges.Remove(edgeId);

    public void ReverseEdge(int edgeId)
    {
        var edge = Edges[edgeId];
        if (!Directed)
            throw new GraphError("У ребра неориентированного графа нет направления");
        if (FindEdge(edge.V, edge.U) is not null)
            throw new GraphError($"Дуга {ArcText(edge.V, edge.U)} уже есть");
        (edge.U, edge.V) = (edge.V, edge.U);
    }

    /// <summary>Соседи вершины: для орграфа — концы исходящих дуг.</summary>
    public List<(int Node, Edge Edge)> Neighbors(int nodeId)
    {
        var result = new List<(int, Edge)>();
        foreach (var edge in OrderedEdges())
        {
            if (edge.U == nodeId)
                result.Add((edge.V, edge));
            else if (!Directed && edge.V == nodeId)
                result.Add((edge.U, edge));
        }
        return result;
    }

    public string ArcText(int u, int v) => $"{Nodes[u].Name} {(Directed ? "→" : "—")} {Nodes[v].Name}";

    public string EdgeText(Edge edge) => ArcText(edge.U, edge.V);

    /// <summary>Меняет тип графа. Возвращает число слитых встречных дуг.</summary>
    public int SetDirected(bool directed)
    {
        if (directed == Directed)
            return 0;
        var merged = 0;
        if (!directed)
        {
            var kept = new Dictionary<(int, int), Edge>();
            foreach (var edge in OrderedEdges())
            {
                var key = (Math.Min(edge.U, edge.V), Math.Max(edge.U, edge.V));
                if (kept.TryGetValue(key, out var first))
                {
                    first.Weight = Math.Min(first.Weight, edge.Weight);
                    Edges.Remove(edge.Id);
                    merged++;
                }
                else
                {
                    kept[key] = edge;
                }
            }
        }
        Directed = directed;
        return merged;
    }

    public void Clear(bool directed)
    {
        Nodes.Clear();
        Edges.Clear();
        Directed = directed;
    }

    // --- порядок и матрицы -------------------------------------------------

    public List<Node> OrderedNodes() =>
        Nodes.Values.OrderBy(n => n.Name, NaturalComparer.Instance).ToList();

    public List<Edge> OrderedEdges() => Edges.Values.OrderBy(e => e.Id).ToList();

    public (List<Node> Nodes, double?[,] Matrix) AdjacencyMatrix()
    {
        var order = OrderedNodes();
        var index = IndexOf(order);
        var matrix = new double?[order.Count, order.Count];
        foreach (var edge in Edges.Values)
        {
            int i = index[edge.U], j = index[edge.V];
            matrix[i, j] = edge.Weight;
            if (!Directed)
                matrix[j, i] = edge.Weight;
        }
        return (order, matrix);
    }

    public (List<Node> Nodes, List<Edge> Edges, int[,] Matrix) IncidenceMatrix()
    {
        var nodes = OrderedNodes();
        var edges = OrderedEdges();
        var index = IndexOf(nodes);
        var matrix = new int[nodes.Count, edges.Count];
        for (var col = 0; col < edges.Count; col++)
        {
            matrix[index[edges[col].U], col] = 1;
            matrix[index[edges[col].V], col] = Directed ? -1 : 1;
        }
        return (nodes, edges, matrix);
    }

    private static Dictionary<int, int> IndexOf(List<Node> order) =>
        order.Select((node, i) => (node.Id, i)).ToDictionary(p => p.Id, p => p.i);

    // --- расположение ------------------------------------------------------

    public void LayoutCircle(double cx, double cy, double radius)
    {
        var order = OrderedNodes();
        if (order.Count == 1)
        {
            order[0].X = cx;
            order[0].Y = cy;
            return;
        }
        for (var i = 0; i < order.Count; i++)
        {
            var angle = -Math.PI / 2 + 2 * Math.PI * i / order.Count;
            order[i].X = cx + radius * Math.Cos(angle);
            order[i].Y = cy + radius * Math.Sin(angle);
        }
    }

    // --- снимки ------------------------------------------------------------

    public GraphData ToData() => new(
        Directed,
        Nodes.Values.OrderBy(n => n.Id)
            .Select(n => new NodeData(n.Id, n.Name, Math.Round(n.X, 1), Math.Round(n.Y, 1)))
            .ToList(),
        OrderedEdges().Select(e => new EdgeData(e.U, e.V, e.Weight)).ToList());

    public static Graph FromData(GraphData data)
    {
        var graph = new Graph(data.Directed);
        foreach (var item in data.Nodes)
        {
            if (graph.Nodes.ContainsKey(item.Id))
                throw new GraphError($"Номер вершины {item.Id} встречается дважды");
            var name = graph.ValidName(item.Name);
            graph.Nodes[item.Id] = new Node(item.Id, name, item.X, item.Y);
        }
        graph._nextNodeId = graph.Nodes.Count == 0 ? 1 : graph.Nodes.Keys.Max() + 1;
        foreach (var item in data.Edges)
            graph.AddEdge(item.From, item.To, item.Weight);
        return graph;
    }

    public static Graph FromMatrix(IReadOnlyList<string> names, double?[,] matrix, bool directed)
    {
        var graph = new Graph(directed);
        var ids = names.Select(name => graph.AddNode(0, 0, name).Id).ToList();
        for (var i = 0; i < names.Count; i++)
        {
            for (var j = 0; j < names.Count; j++)
            {
                if (matrix[i, j] is not { } weight || i == j || (!directed && j < i))
                    continue;
                graph.AddEdge(ids[i], ids[j], weight);
            }
        }
        return graph;
    }

    public Graph Copy() => FromData(ToData());
}
