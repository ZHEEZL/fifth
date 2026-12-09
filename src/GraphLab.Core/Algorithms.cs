namespace GraphLab.Core;

// Обходы в ширину и глубину и алгоритм Дейкстры с записью каждого шага.
//
// Каждый шаг — полный снимок состояния (цвета вершин и рёбер, метки,
// очередь или стек, таблица), поэтому по шагам можно ходить в любую сторону.

public enum AlgorithmKind { Bfs, Dfs, Dijkstra }

public enum NeighborOrder { ByName, ByWeight }

public enum NodeState { Frontier, Current, Visited, Path }

public enum EdgeState { Examine, Tree, Path }

public sealed record Step(
    string Caption,
    string Text,
    IReadOnlyDictionary<int, NodeState> Nodes,
    IReadOnlyDictionary<int, EdgeState> Edges,
    IReadOnlyDictionary<int, string> Badges, // метка рядом с вершиной
    string Structure,
    IReadOnlyList<string[]> Table);

public sealed record Run(
    AlgorithmKind Kind,
    string Title,
    IReadOnlyList<string> Headers,
    int Start,
    int? Target,
    IReadOnlyList<Step> Steps);

public static class Algorithms
{
    public static readonly IReadOnlyList<string> TraversalHeaders = ["Вершина", "№", "Состояние", "Предок", "Вес пути"];
    public static readonly IReadOnlyList<string> DijkstraHeaders = ["Вершина", "Метка", "Предок", "Выделена"];

    public static List<(int Node, Edge Edge)> SortedNeighbors(Graph graph, int nodeId,
                                                              NeighborOrder order = NeighborOrder.ByName)
    {
        var neighbors = graph.Neighbors(nodeId);
        var byName = neighbors.OrderBy(item => graph.Nodes[item.Node].Name, NaturalComparer.Instance);
        return order == NeighborOrder.ByWeight
            ? neighbors.OrderBy(item => item.Edge.Weight)
                .ThenBy(item => graph.Nodes[item.Node].Name, NaturalComparer.Instance).ToList()
            : byName.ToList();
    }

    private static int Require(Graph graph, int? nodeId, string what)
    {
        if (nodeId is not { } id || !graph.Nodes.ContainsKey(id))
            throw new GraphError($"Выберите {what}");
        return id;
    }

    private static string Names(Graph graph, IEnumerable<int> ids) =>
        string.Join(", ", ids.Select(id => graph.Nodes[id].Name));

    private static List<int> Roots(Graph graph, int start) =>
        [start, .. graph.OrderedNodes().Where(n => n.Id != start).Select(n => n.Id)];

    // --- обходы ----------------------------------------------------------------

    private enum Status { Idle, Frontier, Current, Visited }

    private sealed class TraversalLog(Graph graph, AlgorithmKind kind)
    {
        public readonly Dictionary<int, Status> State = graph.Nodes.Keys.ToDictionary(id => id, _ => Status.Idle);
        public readonly Dictionary<int, int> Order = new();
        public readonly List<Step> Steps = [];
        private readonly Dictionary<int, int> _parent = new();
        private readonly Dictionary<int, double> _cost = new();
        private readonly List<int> _tree = [];
        private readonly List<int> _roots = [];

        public void Visit(int nodeId, Edge? edge = null, int source = 0)
        {
            Order[nodeId] = Order.Count + 1;
            if (edge is null)
            {
                _roots.Add(nodeId);
                _cost[nodeId] = 0.0;
            }
            else
            {
                _parent[nodeId] = source;
                _tree.Add(edge.Id);
                _cost[nodeId] = _cost[source] + edge.Weight;
            }
        }

        public void Record(string caption, string text, string structure, int? examine = null)
        {
            var edges = _tree.ToDictionary(id => id, _ => EdgeState.Tree);
            if (examine is { } examined)
                edges[examined] = EdgeState.Examine;
            var table = graph.OrderedNodes().Select(node => new[]
            {
                node.Name,
                Order.TryGetValue(node.Id, out var number) ? number.ToString() : "",
                StatusText(State[node.Id]),
                _parent.TryGetValue(node.Id, out var parent) ? graph.Nodes[parent].Name : "",
                _cost.TryGetValue(node.Id, out var cost) ? Numbers.Format(cost) : "",
            }).ToList();
            Steps.Add(new Step(
                caption,
                text,
                State.Where(p => p.Value != Status.Idle).ToDictionary(p => p.Key, p => ToNodeState(p.Value)),
                edges,
                Order.ToDictionary(p => p.Key, p => p.Value.ToString()),
                structure,
                table));
        }

        private string StatusText(Status status) => status switch
        {
            Status.Idle => "не посещена",
            Status.Frontier => kind == AlgorithmKind.Bfs ? "в очереди" : "в стеке",
            Status.Current => "текущая",
            _ => "обработана",
        };

        private static NodeState ToNodeState(Status status) => status switch
        {
            Status.Frontier => NodeState.Frontier,
            Status.Current => NodeState.Current,
            _ => NodeState.Visited,
        };

        public string Summary(string title)
        {
            var order = Order.OrderBy(p => p.Value).Select(p => p.Key);
            var text = $"{title} завершён: все вершины посещены. Порядок посещения: {Names(graph, order)}.";
            if (_tree.Count > 0)
            {
                var total = _tree.Sum(id => graph.Edges[id].Weight);
                text += $" Рёбер в дереве обхода: {_tree.Count}, их суммарный вес — {Numbers.Format(total)}.";
            }
            if (_roots.Count > 1)
                text += $" Граф несвязный, обход начинался заново из вершин: {Names(graph, _roots.Skip(1))}.";
            return text;
        }
    }

    public static Run Bfs(Graph graph, int? startId, NeighborOrder order = NeighborOrder.ByName)
    {
        var start = Require(graph, startId, "начальную вершину");
        var log = new TraversalLog(graph, AlgorithmKind.Bfs);
        string Name(int id) => graph.Nodes[id].Name;
        var queue = new LinkedList<int>();
        string QueueText() => "Очередь: " + (queue.Count > 0 ? string.Join(", ", queue.Select(Name)) : "пуста");

        foreach (var root in Roots(graph, start))
        {
            if (log.Order.ContainsKey(root))
                continue;
            string caption, text;
            if (root == start)
            {
                caption = $"Старт: {Name(root)}";
                text = $"Все вершины помечены как непосещённые. Начинаем с вершины {Name(root)}: " +
                       "помечаем её посещённой и ставим в очередь.";
            }
            else
            {
                var rest = Roots(graph, start).Where(n => !log.Order.ContainsKey(n));
                caption = $"Новый старт: {Name(root)}";
                text = $"Очередь пуста, но остались непосещённые вершины: {Names(graph, rest)}. " +
                       $"Продолжаем обход с вершины {Name(root)}.";
            }
            log.Visit(root);
            log.State[root] = Status.Frontier;
            queue.AddLast(root);
            log.Record(caption, text, QueueText());

            while (queue.Count > 0)
            {
                var v = queue.First!.Value;
                queue.RemoveFirst();
                log.State[v] = Status.Current;
                var neighbors = SortedNeighbors(graph, v, order);
                text = $"Берём из начала очереди вершину {Name(v)}" +
                       (neighbors.Count > 0 ? " и по очереди просматриваем её соседей." : ". Соседей у неё нет.");
                log.Record($"Из очереди: {Name(v)}", text, QueueText());

                foreach (var (u, edge) in neighbors)
                {
                    var arc = graph.ArcText(v, u);
                    var weight = Numbers.Format(edge.Weight);
                    if (log.Order.ContainsKey(u))
                    {
                        log.Record($"{arc}: пропуск",
                                   $"Ребро {arc} (вес {weight}): вершина {Name(u)} уже посещена — пропускаем её.",
                                   QueueText(), edge.Id);
                        continue;
                    }
                    log.Visit(u, edge, v);
                    log.State[u] = Status.Frontier;
                    queue.AddLast(u);
                    log.Record($"{arc}: {Name(u)} в очередь",
                               $"Ребро {arc} (вес {weight}): вершина {Name(u)} ещё не посещена. Помечаем её " +
                               $"посещённой (№{log.Order[u]}) и ставим в конец очереди.",
                               QueueText(), edge.Id);
                }

                log.State[v] = Status.Visited;
                log.Record($"{Name(v)} обработана",
                           $"Все соседи вершины {Name(v)} просмотрены — вершина обработана.", QueueText());
            }
        }

        log.Record("Обход завершён", log.Summary("Обход в ширину"), QueueText());
        return new Run(AlgorithmKind.Bfs, "Обход в ширину", TraversalHeaders, start, null, log.Steps);
    }

    public static Run Dfs(Graph graph, int? startId, NeighborOrder order = NeighborOrder.ByName)
    {
        var start = Require(graph, startId, "начальную вершину");
        var log = new TraversalLog(graph, AlgorithmKind.Dfs);
        string Name(int id) => graph.Nodes[id].Name;
        var stack = new List<int>();
        string StackText() => stack.Count == 0 ? "Стек: пуст" : "Стек (верх справа): " + string.Join(", ", stack.Select(Name));
        // Для каждой вершины в стеке — её соседи и сколько из них уже просмотрено.
        var pending = new Dictionary<int, (List<(int Node, Edge Edge)> Items, int Next)>();

        foreach (var root in Roots(graph, start))
        {
            if (log.Order.ContainsKey(root))
                continue;
            string caption, text;
            if (root == start)
            {
                caption = $"Старт: {Name(root)}";
                text = $"Все вершины помечены как непосещённые. Начинаем с вершины {Name(root)}: " +
                       "помечаем её посещённой и кладём в стек.";
            }
            else
            {
                var rest = Roots(graph, start).Where(n => !log.Order.ContainsKey(n));
                caption = $"Новый старт: {Name(root)}";
                text = $"Стек пуст, но остались непосещённые вершины: {Names(graph, rest)}. " +
                       $"Продолжаем обход с вершины {Name(root)}.";
            }
            log.Visit(root);
            log.State[root] = Status.Current;
            stack.Add(root);
            pending[root] = (SortedNeighbors(graph, root, order), 0);
            log.Record(caption, text, StackText());

            while (stack.Count > 0)
            {
                var v = stack[^1];
                var (items, next) = pending[v];
                if (next >= items.Count)
                {
                    stack.RemoveAt(stack.Count - 1);
                    log.State[v] = Status.Visited;
                    if (stack.Count > 0)
                    {
                        var back = stack[^1];
                        log.State[back] = Status.Current;
                        log.Record($"Возврат к {Name(back)}",
                                   $"У вершины {Name(v)} не осталось непосещённых соседей — она обработана. " +
                                   $"Возвращаемся к предыдущей вершине {Name(back)}.", StackText());
                    }
                    else
                    {
                        log.Record($"{Name(v)} обработана",
                                   $"У вершины {Name(v)} не осталось непосещённых соседей — она обработана.",
                                   StackText());
                    }
                    continue;
                }

                pending[v] = (items, next + 1);
                var (u, edge) = items[next];
                var arc = graph.ArcText(v, u);
                var weight = Numbers.Format(edge.Weight);
                if (log.Order.ContainsKey(u))
                {
                    log.Record($"{arc}: пропуск",
                               $"Ребро {arc} (вес {weight}): вершина {Name(u)} уже посещена — пропускаем её.",
                               StackText(), edge.Id);
                    continue;
                }
                log.Visit(u, edge, v);
                log.State[v] = Status.Frontier;
                log.State[u] = Status.Current;
                stack.Add(u);
                pending[u] = (SortedNeighbors(graph, u, order), 0);
                log.Record($"{arc}: переход в {Name(u)}",
                           $"Ребро {arc} (вес {weight}): вершина {Name(u)} ещё не посещена. Переходим в неё, " +
                           $"помечаем посещённой (№{log.Order[u]}) и кладём в стек.",
                           StackText(), edge.Id);
            }
        }

        log.Record("Обход завершён", log.Summary("Обход в глубину"), StackText());
        return new Run(AlgorithmKind.Dfs, "Обход в глубину", TraversalHeaders, start, null, log.Steps);
    }

    // --- кратчайший путь ---------------------------------------------------------

    public static Run Dijkstra(Graph graph, int? startId, int? targetId)
    {
        var start = Require(graph, startId, "начальную вершину");
        var target = Require(graph, targetId, "конечную вершину");
        string Name(int id) => graph.Nodes[id].Name;
        var dist = graph.Nodes.Keys.ToDictionary(id => id, _ => double.PositiveInfinity);
        dist[start] = 0.0;
        var prev = new Dictionary<int, (int Node, Edge Edge)>();
        var done = new HashSet<int>();
        var steps = new List<Step>();

        string Label(int id) => Numbers.Format(dist[id]);

        IEnumerable<int> Waiting() => graph.Nodes.Keys.Where(n => !done.Contains(n))
            .OrderBy(n => dist[n]).ThenBy(Name, NaturalComparer.Instance);

        void Record(string caption, string text, int? current = null, int? examine = null, List<int>? path = null)
        {
            path ??= [];
            var pathEdges = path.Skip(1).Select(n => prev[n].Edge.Id).ToHashSet();
            var nodes = new Dictionary<int, NodeState>();
            foreach (var id in graph.Nodes.Keys)
            {
                if (path.Contains(id))
                    nodes[id] = NodeState.Path;
                else if (id == current)
                    nodes[id] = NodeState.Current;
                else if (done.Contains(id))
                    nodes[id] = NodeState.Visited;
                else if (dist[id] < double.PositiveInfinity)
                    nodes[id] = NodeState.Frontier;
            }
            var edges = prev.Values.ToDictionary(p => p.Edge.Id, _ => EdgeState.Tree);
            foreach (var id in pathEdges)
                edges[id] = EdgeState.Path;
            if (examine is { } examined)
                edges[examined] = EdgeState.Examine;
            var waiting = Waiting().Select(n => $"{Name(n)} = {Label(n)}").ToList();
            var structure = "Невыделенные: " + (waiting.Count > 0 ? string.Join(", ", waiting) : "нет");
            var table = graph.OrderedNodes().Select(node => new[]
            {
                node.Name,
                Label(node.Id),
                prev.TryGetValue(node.Id, out var p) ? Name(p.Node) : "",
                done.Contains(node.Id) ? "да" : "",
            }).ToList();
            steps.Add(new Step(caption, text, nodes, edges,
                               graph.Nodes.Keys.ToDictionary(n => n, Label), structure, table));
        }

        List<int> PathTo(int nodeId)
        {
            var path = new List<int> { nodeId };
            while (path[^1] != start)
                path.Add(prev[path[^1]].Node);
            path.Reverse();
            return path;
        }

        Run Result() => new(AlgorithmKind.Dijkstra, "Алгоритм Дейкстры", DijkstraHeaders, start, target, steps);

        Record("Начальные метки",
               $"Всем вершинам, кроме {Name(start)}, присваиваем метку ∞, вершине {Name(start)} — метку 0. " +
               "Все вершины не выделены.");

        if (start == target)
        {
            Record("Путь найден", "Начальная и конечная вершины совпадают — длина пути 0.", path: [start]);
            return Result();
        }

        while (true)
        {
            var next = Waiting().Cast<int?>().FirstOrDefault();
            if (next is not { } u || double.IsInfinity(dist[u]))
            {
                Record("Пути нет",
                       $"У всех невыделенных вершин метка ∞: вершина {Name(target)} недостижима " +
                       $"из {Name(start)}, пути не существует.");
                break;
            }

            done.Add(u);
            if (u == target)
            {
                Record($"Выделяем {Name(u)}",
                       $"Наименьшая метка среди невыделенных — у вершины {Name(u)} ({Label(u)}). " +
                       "Это конечная вершина, значит кратчайший путь найден.", current: u);
                var path = PathTo(target);
                var weights = path.Skip(1).Select(n => Numbers.Format(prev[n].Edge.Weight)).ToList();
                var length = string.Join(" + ", weights) + (weights.Count > 1 ? $" = {Label(target)}" : "");
                Record("Кратчайший путь",
                       $"Кратчайший путь из {Name(start)} в {Name(target)}: " +
                       $"{string.Join(" → ", path.Select(Name))}. Длина: {length}.", path: path);
                break;
            }

            var neighbors = SortedNeighbors(graph, u).Where(item => !done.Contains(item.Node)).ToList();
            var text = $"Среди невыделенных вершин наименьшая метка у {Name(u)} ({Label(u)}). " +
                       $"Выделяем её: это окончательная длина пути до {Name(u)}." +
                       (neighbors.Count > 0 ? " Пересчитываем метки её невыделенных соседей." : " Невыделенных соседей у неё нет.");
            Record($"Выделяем {Name(u)}", text, current: u);

            foreach (var (v, edge) in neighbors)
            {
                var arc = graph.ArcText(u, v);
                var candidate = dist[u] + edge.Weight;
                var weight = Numbers.Format(edge.Weight);
                var expression = $"{Label(u)} + {weight} = {Numbers.Format(candidate)}";
                if (candidate < dist[v])
                {
                    var old = Label(v);
                    dist[v] = candidate;
                    prev[v] = (u, edge);
                    Record($"{arc}: метка {Name(v)} = {Label(v)}",
                           $"Ребро {arc} (вес {weight}): {expression} < {old} — " +
                           $"уменьшаем метку {Name(v)} до {Label(v)}, предок — {Name(u)}.",
                           current: u, examine: edge.Id);
                }
                else
                {
                    Record($"{arc}: без изменений",
                           $"Ребро {arc} (вес {weight}): {expression} ≥ {Label(v)} — " +
                           $"метка {Name(v)} не меняется.",
                           current: u, examine: edge.Id);
                }
            }
        }

        return Result();
    }
}
