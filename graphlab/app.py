"""Главное окно: меню, панель инструментов, холст, боковая панель и строка состояния."""

from __future__ import annotations

import os
import sys
import tkinter as tk
from tkinter import filedialog, messagebox, ttk

from . import fileio
from . import theme as T
from .algorithms import bfs, dfs, dijkstra
from .canvas import ADD_EDGE, ADD_NODE, DELETE, HINTS, SELECT, GraphCanvas
from .matrix_window import MatrixWindow
from .model import Graph, GraphError, format_number, parse_weight
from .sidebar import Sidebar
from .widgets import CheckBox, FlatButton, Segmented, Tooltip

APP_NAME = "Редактор графов"
UNDO_LIMIT = 200
JSON_TYPES = [("Граф (JSON)", "*.json")]
CSV_TYPES = [("Таблица CSV", "*.csv")]
OPEN_TYPES = [("Граф или матрица смежности", "*.json *.csv"), ("Граф (JSON)", "*.json"),
              ("Матрица смежности (CSV)", "*.csv"), ("Все файлы", "*.*")]
# Коды клавиш Windows не зависят от раскладки, поэтому Ctrl+Z работает и в русской.
WINDOWS_KEYS = {78: "n", 79: "o", 83: "s", 90: "z", 89: "y", 77: "m"}


def plural(count: int, one: str, few: str, many: str) -> str:
    """Форма слова для числа: 1 вершина, 2 вершины, 5 вершин."""
    if count % 10 == 1 and count % 100 != 11:
        return one
    if 2 <= count % 10 <= 4 and not 12 <= count % 100 <= 14:
        return few
    return many


class App:
    def __init__(self, root: tk.Tk) -> None:
        self.root = root
        self.graph = Graph()
        self.path: str | None = None
        self.source_name: str | None = None
        self.dirty = False
        self.run = None
        self.step_index = 0
        self.matrix_window: MatrixWindow | None = None
        self._undo: list[dict] = []
        self._redo: list[dict] = []
        self._autoplay = None
        self._status_job = None

        root.configure(background=T.BG)
        width = min(T.px(1280), int(root.winfo_screenwidth() * 0.9))
        height = min(T.px(820), int(root.winfo_screenheight() * 0.85))
        root.geometry(f"{width}x{height}")
        root.minsize(T.px(940), T.px(600))

        self._build_menu()
        self._build_toolbar()
        self._build_statusbar()
        self._build_body()
        self._bind_keys()
        root.protocol("WM_DELETE_WINDOW", self.quit)
        self.set_mode(SELECT)
        self.refresh()

    # --- построение окна ----------------------------------------------------------

    def _build_menu(self) -> None:
        bar = tk.Menu(self.root)
        file = tk.Menu(bar, tearoff=False)
        file.add_command(label="Новый граф", accelerator="Ctrl+N", command=self.new_graph)
        file.add_command(label="Открыть…", accelerator="Ctrl+O", command=self.open_file)
        file.add_command(label="Сохранить", accelerator="Ctrl+S", command=self.save)
        file.add_command(label="Сохранить как…", accelerator="Ctrl+Shift+S", command=self.save_as)
        file.add_separator()
        file.add_command(label="Экспорт матрицы смежности (CSV)…", command=self.export_adjacency)
        file.add_command(label="Экспорт матрицы инцидентности (CSV)…", command=self.export_incidence)
        file.add_separator()
        file.add_command(label="Выход", command=self.quit)
        bar.add_cascade(label="Файл", menu=file)

        edit = tk.Menu(bar, tearoff=False)
        edit.add_command(label="Отменить", accelerator="Ctrl+Z", command=self.undo)
        edit.add_command(label="Повторить", accelerator="Ctrl+Y", command=self.redo)
        edit.add_separator()
        edit.add_command(label="Удалить выделенное", accelerator="Del",
                         command=lambda: self.canvas.delete_selected())
        edit.add_command(label="Расставить вершины по кругу", command=self.layout_circle)
        edit.add_command(label="Очистить граф", command=self.clear_graph)
        bar.add_cascade(label="Правка", menu=edit)

        view = tk.Menu(bar, tearoff=False)
        view.add_command(label="Матрицы смежности и инцидентности", accelerator="Ctrl+M",
                         command=self.show_matrices)
        bar.add_cascade(label="Вид", menu=view)

        algo = tk.Menu(bar, tearoff=False)
        algo.add_command(label="Запустить", accelerator="F5", command=self.run_algorithm)
        algo.add_command(label="Следующий шаг", accelerator="→", command=self.next_step)
        algo.add_command(label="Предыдущий шаг", accelerator="←", command=self.prev_step)
        algo.add_command(label="Автопоказ", accelerator="Пробел", command=self.toggle_autoplay)
        algo.add_command(label="Сбросить", command=self.clear_run)
        bar.add_cascade(label="Алгоритм", menu=algo)
        self.root.configure(menu=bar)

    def _build_toolbar(self) -> None:
        bar = tk.Frame(self.root, background=T.SURFACE, padx=T.px(12), pady=T.px(8))
        bar.pack(fill="x")
        tk.Frame(self.root, height=1, background=T.BORDER).pack(fill="x")

        self.modes = Segmented(bar, [(SELECT, "Выбор"), (ADD_NODE, "Вершина"),
                                     (ADD_EDGE, "Ребро"), (DELETE, "Удаление")], command=self.set_mode)
        self.modes.pack(side="left")
        for key, tip in ((SELECT, "Выбор и перемещение — 1"), (ADD_NODE, "Новые вершины — 2"),
                         (ADD_EDGE, "Новые рёбра — 3"), (DELETE, "Удаление — 4")):
            Tooltip(self.modes.buttons[key], tip)

        self.directed = tk.BooleanVar(value=False)
        CheckBox(bar, "Ориентированный", self.directed, command=self.toggle_directed
                 ).pack(side="left", padx=(T.px(12), 0))

        tk.Frame(bar, width=1, background=T.BORDER).pack(side="left", fill="y", padx=(T.px(16), T.px(12)))
        self.undo_button = FlatButton(bar, "Отменить", command=self.undo, kind="quiet")
        self.undo_button.pack(side="left")
        Tooltip(self.undo_button, "Ctrl+Z")
        self.redo_button = FlatButton(bar, "Повторить", command=self.redo, kind="quiet")
        self.redo_button.pack(side="left", padx=(T.px(4), 0))
        Tooltip(self.redo_button, "Ctrl+Y")

        matrices = FlatButton(bar, "Матрицы", command=self.show_matrices)
        matrices.pack(side="right")
        Tooltip(matrices, "Матрицы смежности и инцидентности — Ctrl+M")
        FlatButton(bar, "По кругу", command=self.layout_circle, kind="quiet").pack(side="right", padx=(0, T.px(8)))

    def _build_body(self) -> None:
        # Разделитель — волосяная линия; за неё можно тянуть, меняя ширину панели.
        body = tk.PanedWindow(self.root, orient="horizontal", sashwidth=max(1, T.px(1)),
                              background=T.BORDER, borderwidth=0, sashrelief="flat", opaqueresize=True,
                              sashcursor="sb_h_double_arrow")
        body.pack(fill="both", expand=True)
        self.canvas = GraphCanvas(body, self)
        self.sidebar = Sidebar(body, self)
        body.add(self.canvas, minsize=T.px(420), stretch="always")
        body.add(self.sidebar, minsize=T.px(340), width=T.px(384), stretch="never")

    def _build_statusbar(self) -> None:
        bar = tk.Frame(self.root, background=T.SURFACE, padx=T.px(12), pady=T.px(6))
        bar.pack(side="bottom", fill="x")
        tk.Frame(self.root, height=1, background=T.BORDER).pack(side="bottom", fill="x")
        self.counts = tk.Label(bar, font=T.FONT_SMALL, foreground=T.MUTED, background=T.SURFACE)
        self.counts.pack(side="right")
        self.status = tk.Label(bar, font=T.FONT_SMALL, foreground=T.INK_SOFT, background=T.SURFACE,
                               anchor="w")
        self.status.pack(side="left", fill="x", expand=True)

    def _bind_keys(self) -> None:
        self.root.bind("<Control-KeyPress>", self._on_control_key)
        self.root.bind("<F5>", lambda _e: self.run_algorithm())
        self.root.bind("<Right>", lambda e: self._step_key(e, self.next_step))
        self.root.bind("<Left>", lambda e: self._step_key(e, self.prev_step))
        self.root.bind("<Home>", lambda e: self._step_key(e, self.first_step))
        self.root.bind("<End>", lambda e: self._step_key(e, self.last_step))
        self.root.bind("<space>", lambda e: self._step_key(e, self.toggle_autoplay))

    @staticmethod
    def _typing(widget) -> bool:
        return isinstance(widget, (tk.Entry, ttk.Entry, ttk.Combobox, tk.Text))

    def _step_key(self, event, action):
        if self._typing(event.widget):
            return None
        action()
        return "break"

    def _on_control_key(self, event):
        if sys.platform == "win32":
            key = WINDOWS_KEYS.get(event.keycode)
        else:
            key = event.keysym.lower()
        shift = bool(event.state & 0x0001)
        if key in ("z", "y") and self._typing(event.widget):
            return None
        actions = {
            "n": self.new_graph,
            "o": self.open_file,
            "s": self.save_as if shift else self.save,
            "z": self.redo if shift else self.undo,
            "y": self.redo,
            "m": self.show_matrices,
        }
        if key in actions:
            actions[key]()
            return "break"
        return None

    # --- общее состояние --------------------------------------------------------

    def refresh(self) -> None:
        self.directed.set(self.graph.directed)
        self.sidebar.refresh_vertices(self.graph)
        self.canvas.redraw()
        self.undo_button.set_enabled(bool(self._undo))
        self.redo_button.set_enabled(bool(self._redo))
        kind = "ориентированный" if self.graph.directed else "неориентированный"
        nodes, edges = len(self.graph.nodes), len(self.graph.edges)
        edge_word = plural(edges, "дуга", "дуги", "дуг") if self.graph.directed else plural(edges, "ребро", "ребра", "рёбер")
        self.counts.configure(
            text=f"{nodes} {plural(nodes, 'вершина', 'вершины', 'вершин')}  ·  {edges} {edge_word}  ·  {kind}")
        name = os.path.basename(self.path) if self.path else (self.source_name or "Новый граф")
        self.root.title(f"{'• ' if self.dirty else ''}{name} — {APP_NAME}")
        if self.matrix_window is not None:
            self.matrix_window.refresh()

    def set_mode(self, mode: str) -> None:
        self.modes.set(mode)
        self.canvas.set_mode(mode)
        self.show_hint()

    def show_hint(self, text: str | None = None) -> None:
        self._cancel_status()
        self.status.configure(text=text or HINTS[self.canvas.mode], foreground=T.INK_SOFT)

    def show_status(self, text: str, error: bool = False) -> None:
        self._cancel_status()
        self.status.configure(text=text, foreground=T.DANGER if error else T.INK)
        self._status_job = self.root.after(5000 if error else 3500, self.show_hint)

    def show_error(self, text: str) -> None:
        self.root.bell()
        self.show_status(text, error=True)

    def _cancel_status(self) -> None:
        if self._status_job:
            self.root.after_cancel(self._status_job)
            self._status_job = None

    def on_selection(self, item) -> None:
        if item is None:
            self.show_hint()
        elif item[0] == "node":
            node = self.graph.nodes[item[1]]
            self.show_hint(f"Вершина {node.name}, степень {self.graph.degree(node.id)}. "
                           f"Двойной щелчок — переименовать, Del — удалить.")
        else:
            edge = self.graph.edges[item[1]]
            self.show_hint(f"Ребро {self.graph.edge_text(edge)}, вес {format_number(edge.weight)}. "
                           f"Двойной щелчок — изменить вес, Del — удалить.")

    def endpoints(self) -> tuple[int | None, int | None]:
        if self.run:
            return self.run.start, self.run.target
        target = self.sidebar.target_id if self.sidebar.algorithm == "dijkstra" else None
        return self.sidebar.start_id, target

    # --- изменения графа ----------------------------------------------------------

    def remember(self) -> None:
        self._undo.append(self.graph.to_dict())
        del self._undo[:-UNDO_LIMIT]
        self._redo.clear()

    def try_change(self, action, keep_run: bool = False) -> str | None:
        """Меняет граф с записью в историю. Возвращает текст ошибки или None."""
        before = self.graph.to_dict()
        try:
            action()
        except GraphError as exc:
            return str(exc)
        self._undo.append(before)
        del self._undo[:-UNDO_LIMIT]
        self._redo.clear()
        self._changed(keep_run)
        return None

    def change(self, action, keep_run: bool = False) -> bool:
        error = self.try_change(action, keep_run)
        if error:
            self.show_error(error)
        return error is None

    def _changed(self, keep_run: bool = False) -> None:
        self.dirty = True
        if not keep_run:
            self.clear_run()
        self.refresh()

    def after_move(self) -> None:
        self._changed(keep_run=True)

    def add_node(self, x: float, y: float):
        self.remember()
        node = self.graph.add_node(x, y)
        self._changed()
        return node

    def add_edge(self, u: int, v: int) -> None:
        created = []
        if self.change(lambda: created.append(self.graph.add_edge(u, v))):
            edge = created[0]
            self.canvas.select(("edge", edge.id))
            self.canvas.edit_edge_weight(edge.id)
            self.show_hint("Введите вес и нажмите Enter. Esc — оставить вес 1.")

    def rename_node(self, node_id: int, text: str) -> str | None:
        if node_id not in self.graph.nodes or self.graph.nodes[node_id].name == text.strip():
            return None
        return self.try_change(lambda: self.graph.rename_node(node_id, text))

    def set_edge_weight(self, edge_id: int, text: str) -> str | None:
        if edge_id not in self.graph.edges:
            return None
        try:
            weight = parse_weight(text)
        except GraphError as exc:
            return str(exc)
        if weight == self.graph.edges[edge_id].weight:
            return None
        return self.try_change(lambda: self.graph.set_weight(edge_id, weight))

    def reverse_edge(self, edge_id: int) -> None:
        self.change(lambda: self.graph.reverse_edge(edge_id))

    def delete_item(self, item) -> None:
        kind, item_id = item
        self.canvas.selected = None
        self.canvas.hover = None
        if kind == "node" and item_id in self.graph.nodes:
            self.change(lambda: self.graph.remove_node(item_id))
        elif kind == "edge" and item_id in self.graph.edges:
            self.change(lambda: self.graph.remove_edge(item_id))

    def set_matrix_cell(self, source: int, target: int, text: str) -> str | None:
        cleaned = text.strip().lower().replace(",", ".")
        edge = self.graph.find_edge(source, target)
        if cleaned in fileio.NO_EDGE or cleaned in ("0.0", "0."):
            if edge is None:
                return None
            return self.try_change(lambda: self.graph.remove_edge(edge.id))
        if source == target:
            return "Петли не поддерживаются"
        try:
            weight = parse_weight(text)
        except GraphError as exc:
            return str(exc)
        if edge is not None:
            return self.try_change(lambda: self.graph.set_weight(edge.id, weight))
        return self.try_change(lambda: self.graph.add_edge(source, target, weight))

    def toggle_directed(self) -> None:
        directed = self.directed.get()
        merged = []
        if self.change(lambda: merged.append(self.graph.set_directed(directed))) and merged[0]:
            self.show_status(f"Встречные дуги слиты в рёбра: {merged[0]}. У каждого оставлен меньший вес.")

    def layout_circle(self) -> None:
        if not self.graph.nodes:
            return
        width = self.canvas.winfo_width() / T.S
        height = self.canvas.winfo_height() / T.S
        radius = max(60.0, min(width, height) / 2 - 70)
        self.change(lambda: self.graph.layout_circle(width / 2, height / 2, radius), keep_run=True)

    def clear_graph(self) -> None:
        if self.graph.nodes and messagebox.askyesno(APP_NAME, "Удалить все вершины и рёбра?", parent=self.root):
            directed = self.graph.directed
            self.change(lambda: self._reset_graph(directed))

    def _reset_graph(self, directed: bool) -> None:
        self.graph.nodes.clear()
        self.graph.edges.clear()
        self.graph.directed = directed

    def _replace_graph(self, data: dict) -> None:
        self.canvas.reset_interaction()
        self.graph = Graph.from_dict(data)
        self.dirty = True
        self.clear_run()
        self.refresh()

    def undo(self) -> None:
        if not self._undo:
            self.show_status("Отменять нечего")
            return
        self._redo.append(self.graph.to_dict())
        self._replace_graph(self._undo.pop())

    def redo(self) -> None:
        if not self._redo:
            self.show_status("Повторять нечего")
            return
        self._undo.append(self.graph.to_dict())
        self._replace_graph(self._redo.pop())

    # --- файлы ----------------------------------------------------------------

    def _load(self, graph: Graph, path: str | None, source_name: str | None) -> None:
        self.canvas.reset_interaction()
        self.graph = graph
        self.path = path
        self.source_name = source_name
        self.dirty = False
        self._undo.clear()
        self._redo.clear()
        self.clear_run()
        self.sidebar.start_id = self.sidebar.target_id = None
        self.refresh()

    def _confirm_discard(self) -> bool:
        if not self.dirty or not self.graph.nodes:
            return True
        answer = messagebox.askyesnocancel(APP_NAME, "Сохранить изменения в текущем графе?", parent=self.root)
        if answer is None:
            return False
        return self.save() if answer else True

    def new_graph(self) -> None:
        if self._confirm_discard():
            self._load(Graph(), None, None)

    def open_file(self, path: str | None = None) -> None:
        if not self._confirm_discard():
            return
        path = path or filedialog.askopenfilename(parent=self.root, title="Открыть граф", filetypes=OPEN_TYPES)
        if not path:
            return
        try:
            if path.lower().endswith(".csv"):
                graph = fileio.import_adjacency_csv(path)
                width = max(self.canvas.winfo_width(), T.px(600)) / T.S
                height = max(self.canvas.winfo_height(), T.px(500)) / T.S
                graph.layout_circle(width / 2, height / 2, max(60.0, min(width, height) / 2 - 70))
                self._load(graph, None, os.path.basename(path))
            else:
                self._load(fileio.load_json(path), path, None)
        except (OSError, GraphError) as exc:
            messagebox.showerror(APP_NAME, f"Не удалось открыть файл.\n\n{exc}", parent=self.root)
            return
        self.show_status(f"Открыт файл {os.path.basename(path)}")

    def save(self) -> bool:
        if not self.path:
            return self.save_as()
        try:
            fileio.save_json(self.graph, self.path)
        except OSError as exc:
            messagebox.showerror(APP_NAME, f"Не удалось сохранить файл.\n\n{exc}", parent=self.root)
            return False
        self.dirty = False
        self.refresh()
        self.show_status(f"Сохранено: {os.path.basename(self.path)}")
        return True

    def save_as(self) -> bool:
        stem = os.path.splitext(self.source_name or os.path.basename(self.path or "граф"))[0]
        path = filedialog.asksaveasfilename(parent=self.root, title="Сохранить граф", defaultextension=".json",
                                            filetypes=JSON_TYPES, initialfile=f"{stem}.json")
        if not path:
            return False
        self.path = path
        self.source_name = None
        return self.save()

    def _export(self, writer, title: str, suffix: str, parent=None) -> None:
        stem = os.path.splitext(self.source_name or os.path.basename(self.path or "граф"))[0]
        path = filedialog.asksaveasfilename(parent=parent or self.root, title=title, defaultextension=".csv",
                                            filetypes=CSV_TYPES, initialfile=f"{stem}-{suffix}.csv")
        if not path:
            return
        try:
            writer(self.graph, path)
        except OSError as exc:
            messagebox.showerror(APP_NAME, f"Не удалось сохранить файл.\n\n{exc}", parent=parent or self.root)
            return
        self.show_status(f"Матрица сохранена: {os.path.basename(path)}")

    def export_adjacency(self, parent=None) -> None:
        self._export(fileio.export_adjacency_csv, "Экспорт матрицы смежности", "смежность", parent)

    def export_incidence(self, parent=None) -> None:
        self._export(fileio.export_incidence_csv, "Экспорт матрицы инцидентности", "инцидентность", parent)

    def show_matrices(self) -> None:
        if self.matrix_window is None:
            self.matrix_window = MatrixWindow(self)
        else:
            self.matrix_window.deiconify()
            self.matrix_window.lift()
            self.matrix_window.focus_set()

    def quit(self) -> None:
        if self._confirm_discard():
            self.root.destroy()

    # --- алгоритмы --------------------------------------------------------------

    def on_setup_changed(self) -> None:
        self.clear_run()
        self.canvas.redraw()

    def set_start(self, node_id: int) -> None:
        self.sidebar.set_start(node_id)
        self.on_setup_changed()

    def set_target(self, node_id: int) -> None:
        self.sidebar.set_algorithm("dijkstra")
        self.sidebar.set_target(node_id)
        self.on_setup_changed()

    def run_algorithm(self) -> None:
        sidebar = self.sidebar
        if not self.graph.nodes:
            self.show_error("Сначала поставьте хотя бы одну вершину")
            return
        try:
            if sidebar.algorithm == "bfs":
                run = bfs(self.graph, sidebar.start_id, sidebar.order)
            elif sidebar.algorithm == "dfs":
                run = dfs(self.graph, sidebar.start_id, sidebar.order)
            else:
                run = dijkstra(self.graph, sidebar.start_id, sidebar.target_id)
        except GraphError as exc:
            self.show_error(str(exc))
            return
        self.stop_autoplay()
        self.canvas.reset_interaction()
        self.run = run
        sidebar.show_run(run)
        self.show_step(0)
        self.canvas.focus_set()

    def show_step(self, index: int) -> None:
        if not self.run:
            return
        self.step_index = max(0, min(index, len(self.run.steps) - 1))
        self.canvas.set_step(self.run.steps[self.step_index])
        self.sidebar.show_step(self.step_index)

    def next_step(self) -> None:
        if not self.run:
            self.run_algorithm()
            return
        self.stop_autoplay()
        self.show_step(self.step_index + 1)

    def prev_step(self) -> None:
        self.stop_autoplay()
        self.show_step(self.step_index - 1)

    def first_step(self) -> None:
        self.stop_autoplay()
        self.show_step(0)

    def last_step(self) -> None:
        if self.run:
            self.stop_autoplay()
            self.show_step(len(self.run.steps) - 1)

    def toggle_autoplay(self) -> None:
        if self._autoplay:
            self.stop_autoplay()
            return
        if not self.run:
            self.run_algorithm()
            if not self.run:
                return
        elif self.step_index >= len(self.run.steps) - 1:
            self.show_step(0)
        self.sidebar.set_playing(True)
        self._autoplay = self.root.after(self.sidebar.delay_ms, self._autoplay_tick)

    def _autoplay_tick(self) -> None:
        self._autoplay = None
        if not self.run or self.step_index >= len(self.run.steps) - 1:
            self.stop_autoplay()
            return
        self.show_step(self.step_index + 1)
        if self.step_index >= len(self.run.steps) - 1:
            self.stop_autoplay()
        else:
            self._autoplay = self.root.after(self.sidebar.delay_ms, self._autoplay_tick)

    def stop_autoplay(self) -> None:
        if self._autoplay:
            self.root.after_cancel(self._autoplay)
            self._autoplay = None
        self.sidebar.set_playing(False)

    def clear_run(self) -> None:
        self.stop_autoplay()
        self.run = None
        self.canvas.set_step(None)
        self.sidebar.clear_run()
