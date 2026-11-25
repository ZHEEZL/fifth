import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from graphlab import fileio  # noqa: E402
from graphlab.algorithms import BY_WEIGHT, bfs, dfs, dijkstra  # noqa: E402
from graphlab.model import Graph, GraphError  # noqa: E402


def build(edges, directed=False):
    graph = Graph(directed)
    ids = {}
    for u, v, w in edges:
        for name in (u, v):
            if name not in ids:
                ids[name] = graph.add_node(0, 0, name).id
        graph.add_edge(ids[u], ids[v], w)
    return graph, ids


def visit_order(run, graph):
    final = run.steps[-1]
    return [graph.nodes[n].name for n in sorted(final.badges, key=lambda n: int(final.badges[n]))]


class ModelTest(unittest.TestCase):
    def test_names_and_duplicates(self):
        graph = Graph()
        a, b = graph.add_node(0, 0), graph.add_node(1, 1)
        self.assertEqual((a.name, b.name), ("A", "B"))
        graph.add_edge(a.id, b.id, 2)
        with self.assertRaises(GraphError):
            graph.add_edge(b.id, a.id)  # неориентированный: то же ребро
        with self.assertRaises(GraphError):
            graph.add_edge(a.id, a.id)
        with self.assertRaises(GraphError):
            graph.rename_node(b.id, "A")

    def test_weight_must_be_positive(self):
        graph, ids = build([("A", "B", 1)])
        edge = next(iter(graph.edges))
        for bad in (0, -1, float("inf")):
            with self.assertRaises(GraphError):
                graph.set_weight(edge, bad)

    def test_remove_node_removes_edges(self):
        graph, ids = build([("A", "B", 1), ("B", "C", 1), ("A", "C", 1)])
        graph.remove_node(ids["B"])
        self.assertEqual(len(graph.edges), 1)

    def test_directed_to_undirected_merges(self):
        graph, ids = build([("A", "B", 5), ("B", "A", 3)], directed=True)
        self.assertEqual(graph.set_directed(False), 1)
        self.assertEqual([e.weight for e in graph.edges.values()], [3])

    def test_matrices(self):
        graph, ids = build([("A", "B", 2), ("B", "C", 4)], directed=True)
        nodes, adj = graph.adjacency_matrix()
        self.assertEqual([n.name for n in nodes], ["A", "B", "C"])
        self.assertEqual(adj, [[None, 2, None], [None, None, 4], [None, None, None]])
        _, edges, inc = graph.incidence_matrix()
        self.assertEqual(inc, [[1, 0], [-1, 1], [0, -1]])

    def test_dict_roundtrip(self):
        graph, ids = build([("A", "B", 2.5), ("B", "C", 4)], directed=True)
        copy = Graph.from_dict(graph.to_dict())
        self.assertEqual(copy.to_dict(), graph.to_dict())


class FileTest(unittest.TestCase):
    def test_lecture_matrix(self):
        text = (";A;B;C\nA;0;1;∞\nB;1;0;2,5\nC;∞;2,5;0\n")
        graph = fileio.parse_adjacency(text)
        self.assertFalse(graph.directed)
        self.assertEqual(sorted(e.weight for e in graph.edges.values()), [1, 2.5])

    def test_matrix_without_names_and_asymmetric(self):
        graph = fileio.parse_adjacency("0,1,0\n0,0,1\n1,0,0\n")
        self.assertTrue(graph.directed)
        self.assertEqual([n.name for n in graph.ordered_nodes()], ["A", "B", "C"])
        self.assertEqual(len(graph.edges), 3)

    def test_bad_matrix(self):
        with self.assertRaises(GraphError):
            fileio.parse_adjacency("0;1\n1;0;1\n")
        with self.assertRaises(GraphError):
            fileio.parse_adjacency(";A;B\nA;0;x1\nB;1;0\n")

    def test_csv_and_json_roundtrip(self):
        graph, _ = build([("A", "B", 1.5), ("B", "C", 2), ("C", "A", 7)])
        with tempfile.TemporaryDirectory() as folder:
            csv_path = os.path.join(folder, "m.csv")
            fileio.export_adjacency_csv(graph, csv_path)
            loaded = fileio.import_adjacency_csv(csv_path)
            self.assertEqual(loaded.adjacency_matrix()[1], graph.adjacency_matrix()[1])

            json_path = os.path.join(folder, "g.json")
            fileio.save_json(graph, json_path)
            self.assertEqual(fileio.load_json(json_path).to_dict(), graph.to_dict())

            fileio.export_incidence_csv(graph, os.path.join(folder, "i.csv"))


class AlgorithmTest(unittest.TestCase):
    def setUp(self):
        #   A — B — D
        #   |   |
        #   C — E      F (отдельно)
        self.graph, self.ids = build([
            ("A", "B", 4), ("A", "C", 1), ("B", "D", 2), ("B", "E", 3), ("C", "E", 1),
        ])
        self.graph.add_node(0, 0, "F")

    def test_bfs_order_and_restart(self):
        run = bfs(self.graph, self.ids["A"])
        self.assertEqual(visit_order(run, self.graph), ["A", "B", "C", "D", "E", "F"])
        self.assertIn("несвязный", run.steps[-1].text)

    def test_dfs_order(self):
        run = dfs(self.graph, self.ids["A"])
        self.assertEqual(visit_order(run, self.graph), ["A", "B", "D", "E", "C", "F"])

    def test_dfs_by_weight(self):
        run = dfs(self.graph, self.ids["A"], BY_WEIGHT)
        self.assertEqual(visit_order(run, self.graph), ["A", "C", "E", "B", "D", "F"])

    def test_dijkstra_path(self):
        run = dijkstra(self.graph, self.ids["A"], self.ids["D"])
        last = run.steps[-1]
        self.assertEqual(last.badges[self.ids["D"]], "6")  # A-B-D = 4+2, а A-C-E-B-D = 7
        path = [self.graph.nodes[n].name for n, s in last.nodes.items() if s == "path"]
        self.assertEqual(sorted(path), ["A", "B", "D"])
        self.assertIn("A → B → D", last.text)
        self.assertIn("4 + 2 = 6", last.text)

    def test_dijkstra_prefers_lighter_detour(self):
        self.graph.set_weight(self.graph.find_edge(self.ids["A"], self.ids["B"]).id, 9)
        run = dijkstra(self.graph, self.ids["A"], self.ids["D"])
        self.assertIn("A → C → E → B → D", run.steps[-1].text)

    def test_dijkstra_unreachable(self):
        run = dijkstra(self.graph, self.ids["A"], self.graph.node_by_name("F").id)
        self.assertEqual(run.steps[-1].caption, "Пути нет")

    def test_dijkstra_directed(self):
        graph, ids = build([("A", "B", 1), ("B", "C", 1), ("C", "A", 1)], directed=True)
        run = dijkstra(graph, ids["A"], ids["C"])
        self.assertEqual(run.steps[-1].badges[ids["C"]], "2")
        run = dijkstra(graph, ids["C"], ids["B"])
        self.assertEqual(run.steps[-1].badges[ids["B"]], "2")


if __name__ == "__main__":
    unittest.main()
