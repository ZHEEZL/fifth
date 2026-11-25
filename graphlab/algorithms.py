"""Обходы в ширину и глубину и алгоритм Дейкстры с записью каждого шага.

Каждый шаг — полный снимок состояния (цвета вершин и рёбер, метки,
очередь или стек, таблица), поэтому по шагам можно ходить в любую сторону.
"""

from __future__ import annotations

import math
from collections import deque
from dataclasses import dataclass, field

from .model import Edge, Graph, GraphError, format_number, natural_key

BY_NAME = "name"
BY_WEIGHT = "weight"


@dataclass
class Step:
    caption: str
    text: str
    nodes: dict[int, str] = field(default_factory=dict)   # frontier / current / visited / path
    edges: dict[int, str] = field(default_factory=dict)   # examine / tree / path
    badges: dict[int, str] = field(default_factory=dict)  # метка рядом с вершиной
    structure: str = ""
    table: list[list[str]] = field(default_factory=list)


@dataclass
class Run:
    kind: str
    title: str
    headers: list[str]
    start: int
    target: int | None
    steps: list[Step]


def sorted_neighbors(graph: Graph, node_id: int, order: str = BY_NAME) -> list[tuple[int, Edge]]:
    def by_name(item):
        return natural_key(graph.nodes[item[0]].name)

    if order == BY_WEIGHT:
        return sorted(graph.neighbors(node_id), key=lambda item: (item[1].weight, by_name(item)))
    return sorted(graph.neighbors(node_id), key=by_name)


def _require(graph: Graph, node_id: int | None, what: str) -> None:
    if node_id is None or node_id not in graph.nodes:
        raise GraphError(f"Выберите {what}")


def _names(graph: Graph, ids) -> str:
    return ", ".join(graph.nodes[i].name for i in ids)


def _roots(graph: Graph, start: int) -> list[int]:
    return [start] + [node.id for node in graph.ordered_nodes() if node.id != start]


# --- обходы ----------------------------------------------------------------

_STATUS = {
    "bfs": {"idle": "не посещена", "frontier": "в очереди", "current": "текущая", "visited": "обработана"},
    "dfs": {"idle": "не посещена", "frontier": "в стеке", "current": "текущая", "visited": "обработана"},
}
TRAVERSAL_HEADERS = ["Вершина", "№", "Состояние", "Предок", "Вес пути"]


class _TraversalLog:
    def __init__(self, graph: Graph, kind: str) -> None:
        self.graph = graph
        self.kind = kind
        self.state = {node_id: "idle" for node_id in graph.nodes}
        self.order: dict[int, int] = {}
        self.parent: dict[int, int] = {}
        self.cost: dict[int, float] = {}
        self.tree: set[int] = set()
        self.roots: list[int] = []
        self.steps: list[Step] = []

    def visit(self, node_id: int, edge: Edge | None = None, source: int | None = None) -> None:
        self.order[node_id] = len(self.order) + 1
        if edge is None:
            self.roots.append(node_id)
            self.cost[node_id] = 0.0
        else:
            self.parent[node_id] = source
            self.tree.add(edge.id)
            self.cost[node_id] = self.cost[source] + edge.weight

    def record(self, caption: str, text: str, structure: str, examine: int | None = None) -> None:
        edges = {edge_id: "tree" for edge_id in self.tree}
        if examine is not None:
            edges[examine] = "examine"
        status = _STATUS[self.kind]
        table = []
        for node in self.graph.ordered_nodes():
            parent = self.parent.get(node.id)
            table.append([
                node.name,
                str(self.order.get(node.id, "")),
                status[self.state[node.id]],
                self.graph.nodes[parent].name if parent is not None else "",
                format_number(self.cost[node.id]) if node.id in self.cost else "",
            ])
        self.steps.append(Step(
            caption=caption,
            text=text,
            nodes={n: s for n, s in self.state.items() if s != "idle"},
            edges=edges,
            badges={n: str(k) for n, k in self.order.items()},
            structure=structure,
            table=table,
        ))

    def summary(self, title: str) -> str:
        order = sorted(self.order, key=self.order.get)
        text = f"{title} завершён: все вершины посещены. Порядок посещения: {_names(self.graph, order)}."
        if self.tree:
            total = sum(self.graph.edges[edge_id].weight for edge_id in self.tree)
            text += (f" Рёбер в дереве обхода: {len(self.tree)}, "
                     f"их суммарный вес — {format_number(total)}.")
        if len(self.roots) > 1:
            text += f" Граф несвязный, обход начинался заново из вершин: {_names(self.graph, self.roots[1:])}."
        return text


def bfs(graph: Graph, start: int, order: str = BY_NAME) -> Run:
    _require(graph, start, "начальную вершину")
    log = _TraversalLog(graph, "bfs")
    name = lambda node_id: graph.nodes[node_id].name  # noqa: E731
    queue: deque[int] = deque()

    def queue_text() -> str:
        return "Очередь: " + (", ".join(name(n) for n in queue) if queue else "пуста")

    for root in _roots(graph, start):
        if root in log.order:
            continue
        if root == start:
            caption = f"Старт: {name(root)}"
            text = (f"Все вершины помечены как непосещённые. Начинаем с вершины {name(root)}: "
                    f"помечаем её посещённой и ставим в очередь.")
        else:
            rest = [n for n in _roots(graph, start) if n not in log.order]
            caption = f"Новый старт: {name(root)}"
            text = (f"Очередь пуста, но остались непосещённые вершины: {_names(graph, rest)}. "
                    f"Продолжаем обход с вершины {name(root)}.")
        log.visit(root)
        log.state[root] = "frontier"
        queue.append(root)
        log.record(caption, text, queue_text())

        while queue:
            v = queue.popleft()
            log.state[v] = "current"
            neighbors = sorted_neighbors(graph, v, order)
            text = f"Берём из начала очереди вершину {name(v)}"
            text += " и по очереди просматриваем её соседей." if neighbors else ". Соседей у неё нет."
            log.record(f"Из очереди: {name(v)}", text, queue_text())

            for u, edge in neighbors:
                arc = graph.arc_text(v, u)
                weight = format_number(edge.weight)
                if u in log.order:
                    log.record(f"{arc}: пропуск",
                               f"Ребро {arc} (вес {weight}): вершина {name(u)} уже посещена — пропускаем её.",
                               queue_text(), examine=edge.id)
                    continue
                log.visit(u, edge, v)
                log.state[u] = "frontier"
                queue.append(u)
                log.record(f"{arc}: {name(u)} в очередь",
                           f"Ребро {arc} (вес {weight}): вершина {name(u)} ещё не посещена. Помечаем её "
                           f"посещённой (№{log.order[u]}) и ставим в конец очереди.",
                           queue_text(), examine=edge.id)

            log.state[v] = "visited"
            log.record(f"{name(v)} обработана",
                       f"Все соседи вершины {name(v)} просмотрены — вершина обработана.", queue_text())

    log.record("Обход завершён", log.summary("Обход в ширину"), queue_text())
    return Run("bfs", "Обход в ширину", TRAVERSAL_HEADERS, start, None, log.steps)


def dfs(graph: Graph, start: int, order: str = BY_NAME) -> Run:
    _require(graph, start, "начальную вершину")
    log = _TraversalLog(graph, "dfs")
    name = lambda node_id: graph.nodes[node_id].name  # noqa: E731
    stack: list[int] = []

    def stack_text() -> str:
        if not stack:
            return "Стек: пуст"
        return "Стек (верх справа): " + ", ".join(name(n) for n in stack)

    for root in _roots(graph, start):
        if root in log.order:
            continue
        if root == start:
            caption = f"Старт: {name(root)}"
            text = (f"Все вершины помечены как непосещённые. Начинаем с вершины {name(root)}: "
                    f"помечаем её посещённой и кладём в стек.")
        else:
            rest = [n for n in _roots(graph, start) if n not in log.order]
            caption = f"Новый старт: {name(root)}"
            text = (f"Стек пуст, но остались непосещённые вершины: {_names(graph, rest)}. "
                    f"Продолжаем обход с вершины {name(root)}.")
        log.visit(root)
        log.state[root] = "current"
        stack.append(root)
        pending = {root: iter(sorted_neighbors(graph, root, order))}
        log.record(caption, text, stack_text())

        while stack:
            v = stack[-1]
            following = next(pending[v], None)
            if following is None:
                stack.pop()
                log.state[v] = "visited"
                if stack:
                    back = stack[-1]
                    log.state[back] = "current"
                    log.record(f"Возврат к {name(back)}",
                               f"У вершины {name(v)} не осталось непосещённых соседей — она обработана. "
                               f"Возвращаемся к предыдущей вершине {name(back)}.", stack_text())
                else:
                    log.record(f"{name(v)} обработана",
                               f"У вершины {name(v)} не осталось непосещённых соседей — она обработана.",
                               stack_text())
                continue

            u, edge = following
            arc = graph.arc_text(v, u)
            weight = format_number(edge.weight)
            if u in log.order:
                log.record(f"{arc}: пропуск",
                           f"Ребро {arc} (вес {weight}): вершина {name(u)} уже посещена — пропускаем её.",
                           stack_text(), examine=edge.id)
                continue
            log.visit(u, edge, v)
            log.state[v] = "frontier"
            log.state[u] = "current"
            stack.append(u)
            pending[u] = iter(sorted_neighbors(graph, u, order))
            log.record(f"{arc}: переход в {name(u)}",
                       f"Ребро {arc} (вес {weight}): вершина {name(u)} ещё не посещена. Переходим в неё, "
                       f"помечаем посещённой (№{log.order[u]}) и кладём в стек.",
                       stack_text(), examine=edge.id)

    log.record("Обход завершён", log.summary("Обход в глубину"), stack_text())
    return Run("dfs", "Обход в глубину", TRAVERSAL_HEADERS, start, None, log.steps)


# --- кратчайший путь ---------------------------------------------------------

DIJKSTRA_HEADERS = ["Вершина", "Метка", "Предок", "Выделена"]


def dijkstra(graph: Graph, start: int, target: int) -> Run:
    _require(graph, start, "начальную вершину")
    _require(graph, target, "конечную вершину")
    name = lambda node_id: graph.nodes[node_id].name  # noqa: E731
    dist = {node_id: math.inf for node_id in graph.nodes}
    dist[start] = 0.0
    prev: dict[int, tuple[int, Edge]] = {}
    done: set[int] = set()
    steps: list[Step] = []

    def label(node_id: int) -> str:
        return format_number(dist[node_id])

    def record(caption: str, text: str, current: int | None = None,
               examine: int | None = None, path: list[int] | None = None) -> None:
        path = path or []
        path_edges = {prev[n][1].id for n in path[1:]}
        nodes = {}
        for node_id in graph.nodes:
            if node_id in path:
                nodes[node_id] = "path"
            elif node_id == current:
                nodes[node_id] = "current"
            elif node_id in done:
                nodes[node_id] = "visited"
            elif dist[node_id] < math.inf:
                nodes[node_id] = "frontier"
        edges = {edge.id: "tree" for _, edge in prev.values()}
        edges.update({edge_id: "path" for edge_id in path_edges})
        if examine is not None:
            edges[examine] = "examine"
        waiting = sorted((n for n in graph.nodes if n not in done),
                         key=lambda n: (dist[n], natural_key(name(n))))
        structure = "Невыделенные: " + (", ".join(f"{name(n)} = {label(n)}" for n in waiting) or "нет")
        table = [[node.name, label(node.id),
                  name(prev[node.id][0]) if node.id in prev else "",
                  "да" if node.id in done else ""]
                 for node in graph.ordered_nodes()]
        steps.append(Step(caption, text, nodes, edges,
                          {n: label(n) for n in graph.nodes}, structure, table))

    def path_to(node_id: int) -> list[int]:
        path = [node_id]
        while path[-1] != start:
            path.append(prev[path[-1]][0])
        return path[::-1]

    record("Начальные метки",
           f"Всем вершинам, кроме {name(start)}, присваиваем метку ∞, вершине {name(start)} — метку 0. "
           f"Все вершины не выделены.")

    if start == target:
        record("Путь найден", "Начальная и конечная вершины совпадают — длина пути 0.", path=[start])
        return Run("dijkstra", "Алгоритм Дейкстры", DIJKSTRA_HEADERS, start, target, steps)

    while True:
        waiting = [n for n in graph.nodes if n not in done]
        u = min(waiting, key=lambda n: (dist[n], natural_key(name(n))), default=None)
        if u is None or math.isinf(dist[u]):
            record("Пути нет",
                   f"У всех невыделенных вершин метка ∞: вершина {name(target)} недостижима "
                   f"из {name(start)}, пути не существует.")
            break

        done.add(u)
        if u == target:
            record(f"Выделяем {name(u)}",
                   f"Наименьшая метка среди невыделенных — у вершины {name(u)} ({label(u)}). "
                   f"Это конечная вершина, значит кратчайший путь найден.", current=u)
            path = path_to(target)
            weights = [format_number(prev[n][1].weight) for n in path[1:]]
            length = " + ".join(weights) + (f" = {label(target)}" if len(weights) > 1 else "")
            record("Кратчайший путь",
                   f"Кратчайший путь из {name(start)} в {name(target)}: "
                   f"{' → '.join(name(n) for n in path)}. Длина: {length}.", path=path)
            break

        neighbors = [(v, e) for v, e in sorted_neighbors(graph, u) if v not in done]
        text = (f"Среди невыделенных вершин наименьшая метка у {name(u)} ({label(u)}). "
                f"Выделяем её: это окончательная длина пути до {name(u)}.")
        text += " Пересчитываем метки её невыделенных соседей." if neighbors else " Невыделенных соседей у неё нет."
        record(f"Выделяем {name(u)}", text, current=u)

        for v, edge in neighbors:
            arc = graph.arc_text(u, v)
            candidate = dist[u] + edge.weight
            expression = f"{label(u)} + {format_number(edge.weight)} = {format_number(candidate)}"
            if candidate < dist[v]:
                old = label(v)
                dist[v] = candidate
                prev[v] = (u, edge)
                record(f"{arc}: метка {name(v)} = {label(v)}",
                       f"Ребро {arc} (вес {format_number(edge.weight)}): {expression} < {old} — "
                       f"уменьшаем метку {name(v)} до {label(v)}, предок — {name(u)}.",
                       current=u, examine=edge.id)
            else:
                record(f"{arc}: без изменений",
                       f"Ребро {arc} (вес {format_number(edge.weight)}): {expression} ≥ {label(v)} — "
                       f"метка {name(v)} не меняется.",
                       current=u, examine=edge.id)

    return Run("dijkstra", "Алгоритм Дейкстры", DIJKSTRA_HEADERS, start, target, steps)
