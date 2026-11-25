"""Модель взвешенного графа и его матричные представления."""

from __future__ import annotations

import itertools
import math
import re
import string
from dataclasses import dataclass

MAX_NAME_LENGTH = 12


class GraphError(ValueError):
    """Ошибка операции над графом. Текст показывается пользователю как есть."""


@dataclass
class Node:
    id: int
    name: str
    x: float
    y: float


@dataclass
class Edge:
    id: int
    u: int
    v: int
    weight: float


def format_number(value: float) -> str:
    """Число без лишних нулей: 3, 2.5, ∞."""
    if math.isinf(value):
        return "∞"
    if float(value).is_integer():
        return str(int(value))
    return f"{value:.6g}"


def check_weight(value: float) -> float:
    value = float(value)
    if not math.isfinite(value) or value <= 0:
        raise GraphError("Вес ребра должен быть положительным числом")
    return value


def parse_weight(text: str) -> float:
    cleaned = text.strip().replace(",", ".")
    if not cleaned:
        raise GraphError("Введите вес ребра")
    try:
        value = float(cleaned)
    except ValueError:
        raise GraphError(f"«{text.strip()}» — не число") from None
    return check_weight(value)


def natural_key(name: str) -> list:
    """Ключ сортировки, при котором A2 идёт раньше A10."""
    return [int(part) if part.isdigit() else part.lower() for part in re.split(r"(\d+)", name)]


class Graph:
    def __init__(self, directed: bool = False) -> None:
        self.directed = directed
        self.nodes: dict[int, Node] = {}
        self.edges: dict[int, Edge] = {}
        self._next_node_id = 1
        self._next_edge_id = 1

    # --- вершины ---------------------------------------------------------

    def add_node(self, x: float, y: float, name: str | None = None) -> Node:
        name = self.free_name() if name is None else self._valid_name(name)
        node = Node(self._next_node_id, name, float(x), float(y))
        self._next_node_id += 1
        self.nodes[node.id] = node
        return node

    def rename_node(self, node_id: int, name: str) -> None:
        self.nodes[node_id].name = self._valid_name(name, exclude=node_id)

    def move_node(self, node_id: int, x: float, y: float) -> None:
        node = self.nodes[node_id]
        node.x, node.y = float(x), float(y)

    def remove_node(self, node_id: int) -> None:
        del self.nodes[node_id]
        for edge_id in [e.id for e in self.edges.values() if node_id in (e.u, e.v)]:
            del self.edges[edge_id]

    def node_by_name(self, name: str) -> Node | None:
        return next((node for node in self.nodes.values() if node.name == name), None)

    def free_name(self) -> str:
        used = {node.name for node in self.nodes.values()}
        for suffix in itertools.count():
            for letter in string.ascii_uppercase:
                name = letter if suffix == 0 else f"{letter}{suffix}"
                if name not in used:
                    return name
        raise AssertionError("unreachable")

    def degree(self, node_id: int) -> int:
        return sum((e.u == node_id) + (e.v == node_id) for e in self.edges.values())

    def _valid_name(self, name: str, exclude: int | None = None) -> str:
        name = name.strip()
        if not name:
            raise GraphError("Имя вершины не может быть пустым")
        if len(name) > MAX_NAME_LENGTH:
            raise GraphError(f"Имя вершины — не длиннее {MAX_NAME_LENGTH} символов")
        if any(node.name == name and node.id != exclude for node in self.nodes.values()):
            raise GraphError(f"Вершина «{name}» уже есть")
        return name

    # --- рёбра -----------------------------------------------------------

    def find_edge(self, u: int, v: int) -> Edge | None:
        for edge in self.edges.values():
            if (edge.u, edge.v) == (u, v):
                return edge
            if not self.directed and (edge.u, edge.v) == (v, u):
                return edge
        return None

    def add_edge(self, u: int, v: int, weight: float = 1.0) -> Edge:
        if u not in self.nodes or v not in self.nodes:
            raise GraphError("Такой вершины нет")
        if u == v:
            raise GraphError("Петли не поддерживаются — соедините две разные вершины")
        if self.find_edge(u, v) is not None:
            raise GraphError(f"Ребро {self.arc_text(u, v)} уже есть")
        edge = Edge(self._next_edge_id, u, v, check_weight(weight))
        self._next_edge_id += 1
        self.edges[edge.id] = edge
        return edge

    def set_weight(self, edge_id: int, weight: float) -> None:
        self.edges[edge_id].weight = check_weight(weight)

    def remove_edge(self, edge_id: int) -> None:
        del self.edges[edge_id]

    def reverse_edge(self, edge_id: int) -> None:
        edge = self.edges[edge_id]
        if not self.directed:
            raise GraphError("У ребра неориентированного графа нет направления")
        if self.find_edge(edge.v, edge.u) is not None:
            raise GraphError(f"Дуга {self.arc_text(edge.v, edge.u)} уже есть")
        edge.u, edge.v = edge.v, edge.u

    def neighbors(self, node_id: int) -> list[tuple[int, Edge]]:
        """Соседи вершины: для орграфа — концы исходящих дуг."""
        result = []
        for edge in self.edges.values():
            if edge.u == node_id:
                result.append((edge.v, edge))
            elif not self.directed and edge.v == node_id:
                result.append((edge.u, edge))
        return result

    def arc_text(self, u: int, v: int) -> str:
        arrow = "→" if self.directed else "—"
        return f"{self.nodes[u].name} {arrow} {self.nodes[v].name}"

    def edge_text(self, edge: Edge) -> str:
        return self.arc_text(edge.u, edge.v)

    def set_directed(self, directed: bool) -> int:
        """Меняет тип графа. Возвращает число слитых встречных дуг."""
        if directed == self.directed:
            return 0
        merged = 0
        if not directed:
            kept: dict[frozenset, Edge] = {}
            for edge in sorted(self.edges.values(), key=lambda e: e.id):
                key = frozenset((edge.u, edge.v))
                if key in kept:
                    kept[key].weight = min(kept[key].weight, edge.weight)
                    del self.edges[edge.id]
                    merged += 1
                else:
                    kept[key] = edge
        self.directed = directed
        return merged

    # --- порядок и матрицы -------------------------------------------------

    def ordered_nodes(self) -> list[Node]:
        return sorted(self.nodes.values(), key=lambda node: natural_key(node.name))

    def ordered_edges(self) -> list[Edge]:
        return sorted(self.edges.values(), key=lambda edge: edge.id)

    def adjacency_matrix(self) -> tuple[list[Node], list[list[float | None]]]:
        order = self.ordered_nodes()
        index = {node.id: i for i, node in enumerate(order)}
        matrix: list[list[float | None]] = [[None] * len(order) for _ in order]
        for edge in self.edges.values():
            i, j = index[edge.u], index[edge.v]
            matrix[i][j] = edge.weight
            if not self.directed:
                matrix[j][i] = edge.weight
        return order, matrix

    def incidence_matrix(self) -> tuple[list[Node], list[Edge], list[list[int]]]:
        nodes = self.ordered_nodes()
        edges = self.ordered_edges()
        index = {node.id: i for i, node in enumerate(nodes)}
        matrix = [[0] * len(edges) for _ in nodes]
        for col, edge in enumerate(edges):
            matrix[index[edge.u]][col] = 1
            matrix[index[edge.v]][col] = -1 if self.directed else 1
        return nodes, edges, matrix

    # --- расположение ------------------------------------------------------

    def layout_circle(self, cx: float, cy: float, radius: float) -> None:
        order = self.ordered_nodes()
        if len(order) == 1:
            order[0].x, order[0].y = cx, cy
            return
        for i, node in enumerate(order):
            angle = -math.pi / 2 + 2 * math.pi * i / len(order)
            node.x = cx + radius * math.cos(angle)
            node.y = cy + radius * math.sin(angle)

    # --- сериализация ------------------------------------------------------

    def to_dict(self) -> dict:
        return {
            "format": "graph",
            "version": 1,
            "directed": self.directed,
            "nodes": [
                {"id": n.id, "name": n.name, "x": round(n.x, 1), "y": round(n.y, 1)}
                for n in sorted(self.nodes.values(), key=lambda n: n.id)
            ],
            "edges": [
                {"from": e.u, "to": e.v, "weight": e.weight} for e in self.ordered_edges()
            ],
        }

    @classmethod
    def from_dict(cls, data: dict) -> Graph:
        try:
            graph = cls(bool(data.get("directed", False)))
            for item in data["nodes"]:
                node_id = int(item["id"])
                if node_id in graph.nodes:
                    raise GraphError(f"Номер вершины {node_id} встречается дважды")
                name = graph._valid_name(str(item["name"]))
                graph.nodes[node_id] = Node(node_id, name, float(item["x"]), float(item["y"]))
            graph._next_node_id = max(graph.nodes, default=0) + 1
            for item in data["edges"]:
                graph.add_edge(int(item["from"]), int(item["to"]), float(item["weight"]))
        except GraphError:
            raise
        except (KeyError, TypeError, ValueError, AttributeError) as exc:
            raise GraphError(f"Неверная структура файла графа ({exc})") from None
        return graph

    @classmethod
    def from_matrix(cls, names: list[str], matrix: list[list[float | None]], directed: bool) -> Graph:
        graph = cls(directed)
        ids = [graph.add_node(0, 0, name).id for name in names]
        for i, row in enumerate(matrix):
            for j, weight in enumerate(row):
                if weight is None or i == j or (not directed and j < i):
                    continue
                graph.add_edge(ids[i], ids[j], weight)
        return graph

    def copy(self) -> Graph:
        return Graph.from_dict(self.to_dict())
