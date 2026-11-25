"""Холст редактора: отрисовка графа и работа мышью."""

from __future__ import annotations

import math
import tkinter as tk

from . import theme as T
from .model import format_number
from .widgets import rounded_rect

SELECT, ADD_NODE, ADD_EDGE, DELETE = "select", "node", "edge", "delete"

HINTS = {
    SELECT: "Перетаскивайте вершины. Двойной щелчок: по вершине — имя, по ребру — вес, "
            "по пустому месту — новая вершина. Del — удалить выделенное.",
    ADD_NODE: "Щёлкните по пустому месту, чтобы поставить вершину",
    ADD_EDGE: "Протяните от одной вершины к другой или щёлкните по ним по очереди",
    DELETE: "Щёлкните по вершине или ребру, чтобы удалить их",
}
CURSORS = {SELECT: "arrow", ADD_NODE: "crosshair", ADD_EDGE: "tcross", DELETE: "X_cursor"}
CURVE_SAMPLES = 18
# Где на ребре пробовать ставить подпись веса: от середины к концам.
LABEL_POSITIONS = (0.5, 0.42, 0.58, 0.34, 0.66, 0.27, 0.73, 0.2, 0.8)


def _bezier(p0, c, p2, t):
    a, b, d = (1 - t) ** 2, 2 * (1 - t) * t, t * t
    return a * p0[0] + b * c[0] + d * p2[0], a * p0[1] + b * c[1] + d * p2[1]


def _toward(x, y, tx, ty, distance):
    dx, dy = tx - x, ty - y
    length = math.hypot(dx, dy)
    if length < 1e-6:
        return x, y
    return x + dx / length * distance, y + dy / length * distance


def _segment_distance(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    if dx == 0 and dy == 0:
        return math.hypot(px - ax, py - ay)
    t = max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))


def _polyline_distance(px, py, points):
    return min(_segment_distance(px, py, *points[i], *points[i + 1]) for i in range(len(points) - 1))


def _boxes_overlap(a, b) -> bool:
    return a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3]


def _box_distance(box, px, py) -> float:
    dx = max(box[0] - px, 0.0, px - box[2])
    dy = max(box[1] - py, 0.0, py - box[3])
    return math.hypot(dx, dy)


class GraphCanvas(tk.Canvas):
    def __init__(self, master, app) -> None:
        super().__init__(master, background=T.CANVAS, highlightthickness=0, borderwidth=0)
        self.app = app
        self.mode = SELECT
        self.selected: tuple[str, int] | None = None
        self.hover: tuple[str, int] | None = None
        self.step = None
        self._drag = None
        self._edge_from: int | None = None
        self._pointer: tuple[int, int] | None = None
        self._editor = None
        self._grid_size = None
        self._press_point = (0, 0)
        self._labels: dict[int, tuple[float, float]] = {}

        self.bind("<Configure>", self._on_resize)
        self.bind("<ButtonPress-1>", self._on_press)
        self.bind("<B1-Motion>", self._on_drag)
        self.bind("<ButtonRelease-1>", self._on_release)
        self.bind("<Double-Button-1>", self._on_double)
        self.bind("<Motion>", self._on_motion)
        self.bind("<Leave>", self._on_leave)
        self.bind("<Button-3>", self._on_context)
        self.bind("<Delete>", lambda _e: self.delete_selected())
        self.bind("<Escape>", self._on_escape)
        for key, mode in (("1", SELECT), ("2", ADD_NODE), ("3", ADD_EDGE), ("4", DELETE)):
            self.bind(key, lambda _e, m=mode: self.app.set_mode(m))

    @property
    def graph(self):
        return self.app.graph

    # --- геометрия -----------------------------------------------------------

    def to_screen(self, node) -> tuple[float, float]:
        return node.x * T.S, node.y * T.S

    def to_model(self, x: float, y: float) -> tuple[float, float]:
        return x / T.S, y / T.S

    def node_radius(self, node) -> float:
        return max(T.NODE_R * T.S, T.FONT_NODE.measure(node.name) / 2 + 9 * T.S)

    def edge_curve(self, edge):
        a, b = self.graph.nodes[edge.u], self.graph.nodes[edge.v]
        ax, ay = self.to_screen(a)
        bx, by = self.to_screen(b)
        dx, dy = bx - ax, by - ay
        length = math.hypot(dx, dy) or 1.0
        bend = 0.0
        if self.graph.directed and self.graph.find_edge(edge.v, edge.u) is not None:
            bend = min(28 * T.S, length * 0.3)
        cx = (ax + bx) / 2 - dy / length * bend
        cy = (ay + by) / 2 + dx / length * bend
        gap = 2 * T.S if self.graph.directed else 0
        start = _toward(ax, ay, cx, cy, self.node_radius(a))
        end = _toward(bx, by, cx, cy, self.node_radius(b) + gap)
        control = (cx, cy) if bend else ((start[0] + end[0]) / 2, (start[1] + end[1]) / 2)
        return start, control, end

    def edge_points(self, edge) -> list[tuple[float, float]]:
        p0, c, p2 = self.edge_curve(edge)
        if c == ((p0[0] + p2[0]) / 2, (p0[1] + p2[1]) / 2):
            return [p0, p2]
        return [_bezier(p0, c, p2, i / CURVE_SAMPLES) for i in range(CURVE_SAMPLES + 1)]

    def edge_label_point(self, edge) -> tuple[float, float]:
        point = self._labels.get(edge.id)
        return point if point is not None else _bezier(*self.edge_curve(edge), 0.5)

    def _layout_labels(self) -> dict[int, tuple[float, float]]:
        """Ставит подписи весов так, чтобы они не наезжали на другие подписи, линии и вершины.

        Подпись сначала пробуется в середине ребра, затем всё дальше от неё вдоль
        самого ребра, и остаётся там, где помех меньше всего.
        """
        edges = self.graph.ordered_edges()
        lines = {edge.id: self.edge_points(edge) for edge in edges}
        nodes = [(*self.to_screen(node), self.node_radius(node)) for node in self.graph.nodes.values()]
        font = T.FONT_MONO_SMALL
        half_h = font.metrics("linespace") / 2 + 2 * T.S
        gap = 4 * T.S
        placed: list[tuple[float, float, float, float]] = []
        result: dict[int, tuple[float, float]] = {}
        for edge in edges:
            curve = self.edge_curve(edge)
            half_w = font.measure(format_number(edge.weight)) / 2 + 6 * T.S
            clearance = max(half_w, half_h) + 12 * T.S
            best = None
            for rank, t in enumerate(LABEL_POSITIONS):
                x, y = _bezier(*curve, t)
                box = (x - half_w - gap, y - half_h - gap, x + half_w + gap, y + half_h + gap)
                score = rank
                score += 100 * sum(_boxes_overlap(box, other) for other in placed)
                score += 100 * sum(_box_distance(box, nx, ny) < r for nx, ny, r in nodes)
                # Подпись у чужой линии читается как её вес.
                score += 20 * sum(_polyline_distance(x, y, points) < clearance
                                  for other_id, points in lines.items() if other_id != edge.id)
                # Две подписи рядом путаются, какая к какому ребру.
                score += 10 * sum(math.hypot(x - cx, y - cy) < 60 * T.S for cx, cy in result.values())
                if best is None or score < best[0]:
                    best = (score, x, y, box)
                if score == 0:
                    break
            placed.append(best[3])
            result[edge.id] = (best[1], best[2])
        return result

    def hit_test(self, x: float, y: float) -> tuple[str, int] | None:
        for node in sorted(self.graph.nodes.values(), key=lambda n: n.id, reverse=True):
            nx, ny = self.to_screen(node)
            if math.hypot(nx - x, ny - y) <= self.node_radius(node) + 2 * T.S:
                return ("node", node.id)
        best = None
        for edge in self.graph.edges.values():
            lx, ly = self.edge_label_point(edge)
            distance = 0.0 if abs(lx - x) < 12 * T.S and abs(ly - y) < 9 * T.S else None
            if distance is None:
                distance = _polyline_distance(x, y, self.edge_points(edge))
            if distance <= 7 * T.S and (best is None or distance < best[0]):
                best = (distance, edge.id)
        return ("edge", best[1]) if best else None

    # --- отрисовка ------------------------------------------------------------

    def _on_resize(self, event) -> None:
        if self._grid_size != (event.width, event.height):
            self._grid_size = (event.width, event.height)
            self._draw_grid(event.width, event.height)
        self.redraw()

    def _draw_grid(self, width: int, height: int) -> None:
        self.delete("grid")
        step = T.GRID_STEP * T.S
        x = step
        while x < width:
            self.create_line(x, 0, x, height, fill=T.GRID, tags=("grid",))
            x += step
        y = step
        while y < height:
            self.create_line(0, y, width, y, fill=T.GRID, tags=("grid",))
            y += step
        self.tag_lower("grid")

    def redraw(self) -> None:
        self.delete("scene")
        self._labels = {}
        if not self.graph.nodes:
            self._draw_empty_state()
            return
        self._labels = self._layout_labels()
        for edge in self.graph.ordered_edges():
            self._draw_edge(edge)
        if self._edge_from is not None and self._pointer is not None:
            source = self.graph.nodes.get(self._edge_from)
            if source is not None:
                sx, sy = self.to_screen(source)
                ex, ey = self._pointer
                sx, sy = _toward(sx, sy, ex, ey, self.node_radius(source))
                self.create_line(sx, sy, ex, ey, fill=T.ACCENT, width=2 * T.S,
                                 arrow="last" if self.graph.directed else "none",
                                 arrowshape=(10 * T.S, 12 * T.S, 4.5 * T.S), tags=("scene",))
        start, target = self.app.endpoints()
        for node in sorted(self.graph.nodes.values(), key=lambda n: n.id):
            self._draw_node(node, start, target)
        self.tag_raise("editor")

    def _draw_empty_state(self) -> None:
        width, height = self.winfo_width(), self.winfo_height()
        self.create_text(width / 2, height / 2 - 14 * T.S, text="Граф пока пуст", font=T.FONT_TITLE,
                         fill=T.INK_SOFT, tags=("scene",))
        self.create_text(width / 2, height / 2 + 12 * T.S,
                         text="Дважды щёлкните по полю, чтобы поставить вершину, или откройте файл (Ctrl+O)",
                         font=T.FONT, fill=T.MUTED, tags=("scene",))

    def _draw_edge(self, edge) -> None:
        state = self.step.edges.get(edge.id) if self.step else None
        selected = self.selected == ("edge", edge.id)
        hovered = self.hover == ("edge", edge.id)
        if selected:
            color, width = T.ACCENT, 3
        elif state:
            color, width = T.EDGE_STATES[state], 3
        elif self.step:
            color, width = T.EDGE_DIM, 2
        else:
            color, width = (T.INK if hovered else T.EDGE), 2
        points = self.edge_points(edge)
        self.create_line(*[c for p in points for c in p], fill=color, width=width * T.S,
                         arrow="last" if self.graph.directed else "none",
                         arrowshape=(10 * T.S, 12 * T.S, 4.5 * T.S),
                         capstyle="round", joinstyle="round", tags=("scene",))

        lx, ly = self.edge_label_point(edge)
        emphasized = selected or state is not None
        text_id = self.create_text(lx, ly, text=format_number(edge.weight), font=T.FONT_MONO_SMALL,
                                   fill=color if emphasized else T.INK_SOFT, tags=("scene",))
        x1, y1, x2, y2 = self.bbox(text_id)
        pad = 4 * T.S
        box = rounded_rect(self, x1 - pad, y1, x2 + pad, y2, 6 * T.S, fill=T.CANVAS,
                           outline=color if emphasized else "", width=T.S, tags=("scene",))
        self.tag_lower(box, text_id)

    def _draw_node(self, node, start, target) -> None:
        x, y = self.to_screen(node)
        r = self.node_radius(node)
        state = self.step.nodes.get(node.id) if self.step else None
        fill, outline = T.NODE_STATES.get(state, (T.NODE_FILL, T.NODE_LINE))
        if self.selected == ("node", node.id):
            ring = r + 5 * T.S
            self.create_oval(x - ring, y - ring, x + ring, y + ring, outline=T.ACCENT,
                             width=2 * T.S, tags=("scene",))
        width = (2.6 if self.hover == ("node", node.id) or self._edge_from == node.id else 2) * T.S
        self.create_oval(x - r, y - r, x + r, y + r, fill=fill, outline=outline, width=width,
                         tags=("scene",))
        self.create_text(x, y, text=node.name, font=T.FONT_NODE, fill=T.INK, tags=("scene",))

        badge = self.step.badges.get(node.id) if self.step else None
        if badge:
            self._draw_badge(x + r * 0.8, y - r * 0.8, badge, outline if state else T.EDGE_DIM)

        marker = "старт" if node.id == start else ("финиш" if node.id == target else None)
        if marker:
            self.create_text(x, y + r + 12 * T.S, text=marker, font=T.FONT_SMALL, fill=T.ACCENT,
                             tags=("scene",))

    def _draw_badge(self, x: float, y: float, text: str, line: str) -> None:
        """Пометка у вершины: номер посещения или метка расстояния."""
        quiet = text == "∞"
        text_id = self.create_text(x, y, text=text, font=T.FONT_MONO_SMALL,
                                   fill=T.MUTED if quiet else T.INK, tags=("scene",))
        x1, y1, x2, y2 = self.bbox(text_id)
        half = max((x2 - x1) / 2 + 4 * T.S, (y2 - y1) / 2 + T.S)
        tag = rounded_rect(self, x - half, y1 - T.S, x + half, y2 + T.S, 6 * T.S,
                           fill=T.WHITE, outline=line, width=T.S, tags=("scene",))
        self.tag_lower(tag, text_id)

    # --- состояние ------------------------------------------------------------

    def set_mode(self, mode: str) -> None:
        self.mode = mode
        self._cancel_edge()
        self.configure(cursor=CURSORS[mode])

    def set_step(self, step) -> None:
        self.step = step
        self.redraw()

    def select(self, item: tuple[str, int] | None) -> None:
        self.selected = item
        self.redraw()
        self.app.on_selection(item)

    def reset_interaction(self) -> None:
        """Сбрасывает выделение и незавершённые действия после смены графа."""
        self.close_editor()
        self.selected = None
        self.hover = None
        self._drag = None
        self._cancel_edge(redraw=False)

    def delete_selected(self) -> None:
        if self.selected:
            item, self.selected = self.selected, None
            self.app.delete_item(item)

    def _cancel_edge(self, redraw: bool = True) -> None:
        if self._edge_from is not None:
            self._edge_from = None
            self._pointer = None
            if redraw:
                self.redraw()
            self.app.show_hint()

    # --- мышь -----------------------------------------------------------------

    def _on_press(self, event) -> None:
        if self._editor:
            self._commit_editor(silent=True)
        self.focus_set()
        hit = self.hit_test(event.x, event.y)
        self._press_point = (event.x, event.y)

        if self.mode == ADD_EDGE:
            self._edge_press(hit, event)
            return
        if self.mode == DELETE:
            if hit:
                self.app.delete_item(hit)
            return
        if hit and hit[0] == "node":
            node = self.graph.nodes[hit[1]]
            nx, ny = self.to_screen(node)
            self._drag = {"id": node.id, "dx": nx - event.x, "dy": ny - event.y, "moved": False}
            self.select(hit)
        elif hit:
            self.select(hit)
        elif self.mode == ADD_NODE:
            node = self.app.add_node(*self.to_model(event.x, event.y))
            self.select(("node", node.id))
        else:
            self.select(None)

    def _edge_press(self, hit, event) -> None:
        if not hit or hit[0] != "node":
            self._cancel_edge()
            return
        if self._edge_from is None or self._edge_from == hit[1]:
            self._edge_from = hit[1]
            self._pointer = (event.x, event.y)
            self.redraw()
            self.app.show_hint("Отпустите кнопку над второй вершиной или щёлкните по ней. Esc — отмена.")
        else:
            source = self._edge_from
            self._cancel_edge()
            self.app.add_edge(source, hit[1])

    def _on_drag(self, event) -> None:
        if self._drag:
            if not self._drag["moved"]:
                if math.hypot(event.x - self._press_point[0], event.y - self._press_point[1]) < 3:
                    return
                self.app.remember()
                self._drag["moved"] = True
            node = self.graph.nodes[self._drag["id"]]
            r = self.node_radius(node)
            x = min(max(event.x + self._drag["dx"], r + 2), self.winfo_width() - r - 2)
            y = min(max(event.y + self._drag["dy"], r + 2), self.winfo_height() - r - 2)
            self.graph.move_node(node.id, *self.to_model(x, y))
            self.redraw()
        elif self._edge_from is not None:
            self._update_pointer(event)

    def _on_release(self, event) -> None:
        if self._drag:
            moved = self._drag["moved"]
            self._drag = None
            if moved:
                self.app.after_move()
            return
        if self.mode == ADD_EDGE and self._edge_from is not None:
            hit = self.hit_test(event.x, event.y)
            if hit and hit[0] == "node" and hit[1] != self._edge_from:
                source = self._edge_from
                self._cancel_edge()
                self.app.add_edge(source, hit[1])
            elif hit is None:
                dragged = math.hypot(event.x - self._press_point[0], event.y - self._press_point[1]) > 6
                if dragged:
                    self._cancel_edge()

    def _on_double(self, event) -> None:
        if self.mode not in (SELECT, ADD_NODE):
            return
        hit = self.hit_test(event.x, event.y)
        if hit and hit[0] == "node":
            self.edit_node_name(hit[1])
        elif hit:
            self.edit_edge_weight(hit[1])
        elif self.mode == SELECT:
            node = self.app.add_node(*self.to_model(event.x, event.y))
            self.select(("node", node.id))

    def _on_motion(self, event) -> None:
        hit = self.hit_test(event.x, event.y)
        if self._edge_from is not None:
            self.hover = hit if hit and hit[0] == "node" else None
            self._update_pointer(event)
            return
        if self.mode == ADD_EDGE and hit and hit[0] == "edge":
            hit = None
        if hit != self.hover:
            self.hover = hit
            if self.mode == SELECT:
                self.configure(cursor="fleur" if hit and hit[0] == "node" else
                               ("hand2" if hit else CURSORS[SELECT]))
            self.redraw()

    def _update_pointer(self, event) -> None:
        self._pointer = (event.x, event.y)
        self.redraw()

    def _on_leave(self, _event) -> None:
        if self.hover is not None:
            self.hover = None
            self.redraw()

    def _on_escape(self, _event) -> None:
        if self._edge_from is not None:
            self._cancel_edge()
        elif self.selected:
            self.select(None)

    def _on_context(self, event) -> None:
        self._cancel_edge()
        hit = self.hit_test(event.x, event.y)
        menu = tk.Menu(self, tearoff=False, font=T.FONT)
        if hit and hit[0] == "node":
            self.select(hit)
            node_id = hit[1]
            menu.add_command(label="Переименовать", command=lambda: self.edit_node_name(node_id))
            menu.add_command(label="Сделать начальной", command=lambda: self.app.set_start(node_id))
            menu.add_command(label="Сделать конечной (путь)", command=lambda: self.app.set_target(node_id))
            menu.add_separator()
            menu.add_command(label="Удалить вершину", command=lambda: self.app.delete_item(hit))
        elif hit:
            self.select(hit)
            edge_id = hit[1]
            menu.add_command(label="Изменить вес", command=lambda: self.edit_edge_weight(edge_id))
            if self.graph.directed:
                menu.add_command(label="Развернуть дугу", command=lambda: self.app.reverse_edge(edge_id))
            menu.add_separator()
            menu.add_command(label="Удалить ребро", command=lambda: self.app.delete_item(hit))
        else:
            x, y = self.to_model(event.x, event.y)
            menu.add_command(label="Поставить вершину здесь",
                             command=lambda: self.select(("node", self.app.add_node(x, y).id)))
        try:
            menu.tk_popup(event.x_root, event.y_root)
        finally:
            menu.grab_release()

    # --- правка прямо на холсте ----------------------------------------------

    def edit_node_name(self, node_id: int) -> None:
        node = self.graph.nodes.get(node_id)
        if node:
            self.open_editor(*self.to_screen(node), node.name,
                             lambda text: self.app.rename_node(node_id, text))

    def edit_edge_weight(self, edge_id: int) -> None:
        edge = self.graph.edges.get(edge_id)
        if edge:
            self.open_editor(*self.edge_label_point(edge), format_number(edge.weight),
                             lambda text: self.app.set_edge_weight(edge_id, text))

    def open_editor(self, x: float, y: float, value: str, on_commit) -> None:
        self.close_editor()
        thickness = max(1, round(2 * T.S))
        entry = tk.Entry(self, font=T.FONT_MONO, justify="center", width=max(5, len(value) + 2),
                         relief="flat", borderwidth=0, highlightthickness=thickness,
                         highlightcolor=T.ACCENT, highlightbackground=T.ACCENT,
                         background=T.WHITE, foreground=T.INK, insertbackground=T.INK)
        entry.insert(0, value)
        entry.select_range(0, "end")
        window = self.create_window(x, y, window=entry, tags=("editor",))
        editor = {"entry": entry, "window": window, "commit": on_commit}
        self._editor = editor
        entry.bind("<Return>", lambda _e: self._commit_editor() or "break")
        entry.bind("<KP_Enter>", lambda _e: self._commit_editor() or "break")
        entry.bind("<Escape>", lambda _e: self.close_editor(refocus=True) or "break")
        entry.bind("<FocusOut>", lambda _e: self._commit_editor(silent=True) if self._editor is editor else None)
        entry.focus_set()

    def _commit_editor(self, silent: bool = False) -> None:
        editor = self._editor
        if not editor:
            return
        error = editor["commit"](editor["entry"].get())
        if error and not silent:
            self.app.show_error(error)
            editor["entry"].configure(highlightcolor=T.DANGER, highlightbackground=T.DANGER)
            editor["entry"].focus_set()
            return
        if error:
            self.app.show_error(error)
        self.close_editor(refocus=not silent)

    def close_editor(self, refocus: bool = False) -> None:
        editor, self._editor = self._editor, None
        if editor:
            self.delete(editor["window"])
            editor["entry"].destroy()
            if refocus:
                self.focus_set()
