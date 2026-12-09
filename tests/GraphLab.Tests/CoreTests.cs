using GraphLab.Core;
using Xunit;

namespace GraphLab.Tests;

internal static class Build
{
    public static (Graph Graph, Dictionary<string, int> Ids) Graph(
        IEnumerable<(string U, string V, double W)> edges, bool directed = false)
    {
        var graph = new Graph(directed);
        var ids = new Dictionary<string, int>();
        foreach (var (u, v, w) in edges)
        {
            foreach (var name in new[] { u, v })
                if (!ids.ContainsKey(name))
                    ids[name] = graph.AddNode(0, 0, name).Id;
            graph.AddEdge(ids[u], ids[v], w);
        }
        return (graph, ids);
    }

    public static List<string> VisitOrder(Run run, Graph graph)
    {
        var final = run.Steps[^1];
        return final.Badges.OrderBy(p => int.Parse(p.Value)).Select(p => graph.Nodes[p.Key].Name).ToList();
    }
}

public class ModelTests
{
    [Fact]
    public void NamesAndDuplicates()
    {
        var graph = new Graph();
        var a = graph.AddNode(0, 0);
        var b = graph.AddNode(1, 1);
        Assert.Equal(("A", "B"), (a.Name, b.Name));
        graph.AddEdge(a.Id, b.Id, 2);
        Assert.Throws<GraphError>(() => graph.AddEdge(b.Id, a.Id)); // неориентированный: то же ребро
        Assert.Throws<GraphError>(() => graph.AddEdge(a.Id, a.Id));
        Assert.Throws<GraphError>(() => graph.RenameNode(b.Id, "A"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.PositiveInfinity)]
    public void WeightMustBePositive(double bad)
    {
        var (graph, _) = Build.Graph([("A", "B", 1)]);
        var edge = graph.Edges.Keys.First();
        Assert.Throws<GraphError>(() => graph.SetWeight(edge, bad));
    }

    [Fact]
    public void RemoveNodeRemovesEdges()
    {
        var (graph, ids) = Build.Graph([("A", "B", 1), ("B", "C", 1), ("A", "C", 1)]);
        graph.RemoveNode(ids["B"]);
        Assert.Single(graph.Edges);
    }

    [Fact]
    public void DirectedToUndirectedMerges()
    {
        var (graph, _) = Build.Graph([("A", "B", 5), ("B", "A", 3)], directed: true);
        Assert.Equal(1, graph.SetDirected(false));
        Assert.Equal([3.0], graph.Edges.Values.Select(e => e.Weight));
    }

    [Fact]
    public void Matrices()
    {
        var (graph, _) = Build.Graph([("A", "B", 2), ("B", "C", 4)], directed: true);
        var (nodes, adj) = graph.AdjacencyMatrix();
        Assert.Equal(["A", "B", "C"], nodes.Select(n => n.Name));
        Assert.Equal(new double?[,] { { null, 2, null }, { null, null, 4 }, { null, null, null } }, adj);
        var (_, _, inc) = graph.IncidenceMatrix();
        Assert.Equal(new[,] { { 1, 0 }, { -1, 1 }, { 0, -1 } }, inc);
    }

    [Fact]
    public void DataRoundtrip()
    {
        var (graph, _) = Build.Graph([("A", "B", 2.5), ("B", "C", 4)], directed: true);
        var copy = Graph.FromData(graph.ToData());
        Assert.Equal(FileIO.ToJson(graph), FileIO.ToJson(copy));
    }

    [Fact]
    public void NaturalOrder()
    {
        var graph = new Graph();
        foreach (var name in new[] { "A10", "b", "A2", "a1" })
            graph.AddNode(0, 0, name);
        Assert.Equal(["a1", "A2", "A10", "b"], graph.OrderedNodes().Select(n => n.Name));
    }

    [Theory]
    [InlineData(3.0, "3")]
    [InlineData(2.5, "2.5")]
    [InlineData(double.PositiveInfinity, "∞")]
    [InlineData(1.0 / 3, "0.333333")]
    public void FormatNumber(double value, string expected) => Assert.Equal(expected, Numbers.Format(value));
}

public class FileTests
{
    [Fact]
    public void LectureMatrix()
    {
        var graph = FileIO.ParseAdjacency(";A;B;C\nA;0;1;∞\nB;1;0;2,5\nC;∞;2,5;0\n");
        Assert.False(graph.Directed);
        Assert.Equal([1.0, 2.5], graph.Edges.Values.Select(e => e.Weight).Order());
    }

    [Fact]
    public void MatrixWithoutNamesAndAsymmetric()
    {
        var graph = FileIO.ParseAdjacency("0,1,0\n0,0,1\n1,0,0\n");
        Assert.True(graph.Directed);
        Assert.Equal(["A", "B", "C"], graph.OrderedNodes().Select(n => n.Name));
        Assert.Equal(3, graph.Edges.Count);
    }

    [Fact]
    public void BadMatrix()
    {
        Assert.Throws<GraphError>(() => FileIO.ParseAdjacency("0;1\n1;0;1\n"));
        Assert.Throws<GraphError>(() => FileIO.ParseAdjacency(";A;B\nA;0;x1\nB;1;0\n"));
    }

    [Fact]
    public void BadJson()
    {
        Assert.Throws<GraphError>(() => FileIO.FromJson("{"));
        Assert.Throws<GraphError>(() => FileIO.FromJson("[]"));
        Assert.Throws<GraphError>(() => FileIO.FromJson("{\"nodes\": [{\"id\": 1}], \"edges\": []}"));
    }

    [Fact]
    public void CsvAndJsonRoundtrip()
    {
        var (graph, _) = Build.Graph([("A", "B", 1.5), ("B", "C", 2), ("C", "A", 7)]);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var csvPath = Path.Combine(folder.FullName, "m.csv");
            FileIO.ExportAdjacencyCsv(graph, csvPath);
            var loaded = FileIO.ImportAdjacencyCsv(csvPath);
            Assert.Equal(graph.AdjacencyMatrix().Matrix, loaded.AdjacencyMatrix().Matrix);

            var jsonPath = Path.Combine(folder.FullName, "g.json");
            FileIO.SaveJson(graph, jsonPath);
            Assert.Equal(FileIO.ToJson(graph), FileIO.ToJson(FileIO.LoadJson(jsonPath)));

            FileIO.ExportIncidenceCsv(graph, Path.Combine(folder.FullName, "i.csv"));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void ExamplesLoad()
    {
        var examples = Path.Combine(AppContext.BaseDirectory, "examples");
        Assert.Equal(8, FileIO.LoadJson(Path.Combine(examples, "sample.json")).Nodes.Count);
        Assert.True(FileIO.LoadJson(Path.Combine(examples, "directed.json")).Directed);
        var lecture = FileIO.ImportAdjacencyCsv(Path.Combine(examples, "lecture-matrix.csv"));
        Assert.Equal(6, lecture.Nodes.Count);
    }
}

public class AlgorithmTests
{
    private readonly Graph _graph;
    private readonly Dictionary<string, int> _ids;

    public AlgorithmTests()
    {
        //   A — B — D
        //   |   |
        //   C — E      F (отдельно)
        (_graph, _ids) = Build.Graph([("A", "B", 4), ("A", "C", 1), ("B", "D", 2), ("B", "E", 3), ("C", "E", 1)]);
        _graph.AddNode(0, 0, "F");
    }

    [Fact]
    public void BfsOrderAndRestart()
    {
        var run = Algorithms.Bfs(_graph, _ids["A"]);
        Assert.Equal(["A", "B", "C", "D", "E", "F"], Build.VisitOrder(run, _graph));
        Assert.Contains("несвязный", run.Steps[^1].Text);
    }

    [Fact]
    public void DfsOrder()
    {
        var run = Algorithms.Dfs(_graph, _ids["A"]);
        Assert.Equal(["A", "B", "D", "E", "C", "F"], Build.VisitOrder(run, _graph));
    }

    [Fact]
    public void DfsByWeight()
    {
        var run = Algorithms.Dfs(_graph, _ids["A"], NeighborOrder.ByWeight);
        Assert.Equal(["A", "C", "E", "B", "D", "F"], Build.VisitOrder(run, _graph));
    }

    [Fact]
    public void DijkstraPath()
    {
        var run = Algorithms.Dijkstra(_graph, _ids["A"], _ids["D"]);
        var last = run.Steps[^1];
        Assert.Equal("6", last.Badges[_ids["D"]]); // A-B-D = 4+2, а A-C-E-B-D = 7
        var path = last.Nodes.Where(p => p.Value == NodeState.Path).Select(p => _graph.Nodes[p.Key].Name).Order();
        Assert.Equal(["A", "B", "D"], path);
        Assert.Contains("A → B → D", last.Text);
        Assert.Contains("4 + 2 = 6", last.Text);
    }

    [Fact]
    public void DijkstraPrefersLighterDetour()
    {
        _graph.SetWeight(_graph.FindEdge(_ids["A"], _ids["B"])!.Id, 9);
        var run = Algorithms.Dijkstra(_graph, _ids["A"], _ids["D"]);
        Assert.Contains("A → C → E → B → D", run.Steps[^1].Text);
    }

    [Fact]
    public void DijkstraUnreachable()
    {
        var run = Algorithms.Dijkstra(_graph, _ids["A"], _graph.NodeByName("F")!.Id);
        Assert.Equal("Пути нет", run.Steps[^1].Caption);
    }

    [Fact]
    public void DijkstraDirected()
    {
        var (graph, ids) = Build.Graph([("A", "B", 1), ("B", "C", 1), ("C", "A", 1)], directed: true);
        Assert.Equal("2", Algorithms.Dijkstra(graph, ids["A"], ids["C"]).Steps[^1].Badges[ids["C"]]);
        Assert.Equal("2", Algorithms.Dijkstra(graph, ids["C"], ids["B"]).Steps[^1].Badges[ids["B"]]);
    }

    [Fact]
    public void MissingStartIsReported()
    {
        var error = Assert.Throws<GraphError>(() => Algorithms.Bfs(_graph, null));
        Assert.Equal("Выберите начальную вершину", error.Message);
    }
}
