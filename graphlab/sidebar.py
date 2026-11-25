"""Боковая панель: выбор алгоритма и пошаговый просмотр его работы."""

from __future__ import annotations

import tkinter as tk
from tkinter import ttk

from . import theme as T
from .algorithms import BY_NAME, BY_WEIGHT
from .widgets import FlatButton, Segmented, Tooltip

ALGORITHMS = [("bfs", "В ширину"), ("dfs", "В глубину"), ("dijkstra", "Кратчайший путь")]
ORDERS = [(BY_NAME, "по имени"), (BY_WEIGHT, "по весу ребра")]
NOTES = {
    "bfs": "Обход слоями: сначала все соседи начальной вершины, затем их соседи и так далее",
    "dfs": "Обход вглубь: идём к первому непосещённому соседу, а когда их нет — возвращаемся назад",
    "dijkstra": "Алгоритм Дейкстры: путь с наименьшей суммой весов между двумя вершинами",
}
PLACEHOLDER = (
    "Выберите алгоритм и вершины, затем нажмите «Запустить» или F5. "
    "Шаги листаются кнопками или стрелками ← →, пробел включает автопоказ."
)
FIGURE_SPACE = "\u2007"
COLUMN_WIDTHS = {"Вершина": 64, "№": 36, "Состояние": 92, "Предок": 60, "Вес пути": 68,
                 "Метка": 60, "Выделена": 68}


class Sidebar(tk.Frame):
    def __init__(self, master, app) -> None:
        super().__init__(master, background=T.SURFACE)
        self.app = app
        self.algorithm = "bfs"
        self.start_id: int | None = None
        self.target_id: int | None = None
        self.run = None
        self._ids: list[int] = []
        self._wrapped: list[tk.Label] = []
        pad = T.px(16)

        # --- выбор алгоритма ---
        top = self._frame(self)
        top.pack(fill="x", padx=pad, pady=(pad, 0))
        self._label(top, "Алгоритм", T.FONT_TITLE).pack(anchor="w")
        self.switch = Segmented(top, ALGORITHMS, command=self._on_algorithm)
        self.switch.pack(anchor="w", pady=(T.px(8), 0))
        self.note = self._label(top, NOTES["bfs"], T.FONT_SMALL, T.MUTED, wrap=True)
        self.note.pack(fill="x", pady=(T.px(8), 0))

        form = self._frame(top)
        form.pack(fill="x", pady=(T.px(12), 0))
        form.columnconfigure(1, weight=1)
        self.start_box = self._combo(form, self._on_start)
        self.target_box = self._combo(form, self._on_target)
        self.order_box = self._combo(form, self._on_order)
        self.order_box.configure(values=[label for _, label in ORDERS])
        self.order_box.current(0)
        self._rows = {}
        for row, (key, text, box) in enumerate((
            ("start", "Начало", self.start_box),
            ("target", "Конец", self.target_box),
            ("order", "Соседи", self.order_box),
        )):
            label = self._label(form, text, T.FONT, T.INK_SOFT)
            label.grid(row=row, column=0, sticky="w", padx=(0, T.px(12)), pady=T.px(4))
            box.grid(row=row, column=1, sticky="ew", pady=T.px(4))
            self._rows[key] = (label, box)

        actions = self._frame(top)
        actions.pack(fill="x", pady=(T.px(12), 0))
        self.run_button = FlatButton(actions, "Запустить", command=app.run_algorithm, kind="primary",
                                     padx=T.px(16), pady=T.px(6))
        self.run_button.pack(side="left")
        Tooltip(self.run_button, "F5")
        self.reset_button = FlatButton(actions, "Сбросить", command=app.clear_run, pady=T.px(6))
        self.reset_button.pack(side="left", padx=(T.px(8), 0))

        tk.Frame(self, height=1, background=T.BORDER).pack(fill="x", pady=(pad, 0))

        # --- ход алгоритма ---
        steps = self._frame(self)
        steps.pack(fill="both", expand=True, padx=pad, pady=pad)

        head = self._frame(steps)
        head.pack(fill="x")
        self.title = self._label(head, "Ход алгоритма", T.FONT_TITLE)
        self.title.pack(side="left")
        self.counter = self._label(head, "", T.FONT_SMALL, T.MUTED)
        self.counter.pack(side="right")

        controls = self._frame(steps)
        controls.pack(fill="x", pady=(T.px(8), 0))
        self.first_button = self._control(controls, "«", app.first_step, "К первому шагу — Home")
        self.prev_button = self._control(controls, "‹ Назад", app.prev_step, "Предыдущий шаг — ←")
        self.play_button = self._control(controls, "Авто", app.toggle_autoplay, "Автопоказ — пробел")
        self.play_button.configure(width=6)  # «Авто» и «Пауза» не сдвигают соседние кнопки
        self.next_button = self._control(controls, "Вперёд ›", app.next_step, "Следующий шаг — →")
        self.last_button = self._control(controls, "»", app.last_step, "К последнему шагу — End")

        speed = self._frame(steps)
        speed.pack(fill="x", pady=(T.px(8), 0))
        self._label(speed, "Пауза автопоказа", T.FONT_SMALL, T.MUTED).pack(side="left")
        self.delay = tk.DoubleVar(value=0.8)
        self.delay_label = self._label(speed, "", T.FONT_SMALL, T.INK_SOFT)
        self.delay_label.pack(side="right")
        ttk.Scale(speed, from_=0.2, to=2.0, variable=self.delay, command=lambda _v: self._show_delay()
                  ).pack(side="right", fill="x", expand=True, padx=(T.px(12), T.px(8)))
        self._show_delay()

        card = tk.Frame(steps, background=T.BG, padx=T.px(12), pady=T.px(12))
        card.pack(fill="x", pady=(T.px(12), 0))
        self.caption = self._label(card, "Пошаговая демонстрация", T.FONT_BOLD, background=T.BG, wrap=True)
        self.caption.pack(fill="x")
        self.text = self._label(card, PLACEHOLDER, T.FONT, T.INK, background=T.BG, wrap=True)
        self.text.pack(fill="x", pady=(T.px(4), 0))
        self.structure = self._label(card, "", T.FONT_SMALL, T.INK_SOFT, background=T.BG, wrap=True)
        card.bind("<Configure>", self._rewrap)

        # --- таблица вершин или список шагов: одно место на двоих ---
        self.view_switch = Segmented(steps, [("table", "Вершины"), ("log", "Все шаги")],
                                     command=self._show_view)
        self.views = self._frame(steps)

        self.table_frame = self._frame(self.views)
        self.table = ttk.Treeview(self.table_frame, show="headings", selectmode="none")
        table_scroll = ttk.Scrollbar(self.table_frame, orient="vertical", command=self.table.yview)
        self.table.configure(yscrollcommand=table_scroll.set)
        self.table.pack(side="left", fill="both", expand=True)
        table_scroll.pack(side="right", fill="y")
        for state, tint in T.ROW_TINTS.items():
            self.table.tag_configure(state, background=tint)

        self.log_frame = self._frame(self.views)
        self.log = tk.Listbox(self.log_frame, font=T.FONT_SMALL, background=T.WHITE, foreground=T.INK,
                              selectbackground=T.ACCENT_SOFT, selectforeground=T.INK, activestyle="none",
                              borderwidth=0, highlightthickness=1, highlightbackground=T.BORDER,
                              highlightcolor=T.BORDER, exportselection=False)
        log_scroll = ttk.Scrollbar(self.log_frame, orient="vertical", command=self.log.yview)
        self.log.configure(yscrollcommand=log_scroll.set)
        self.log.pack(side="left", fill="both", expand=True)
        log_scroll.pack(side="right", fill="y")
        self.log.bind("<<ListboxSelect>>", self._on_log_select)

        self._apply_algorithm()
        self.clear_run()

    # --- конструкторы ---------------------------------------------------------

    def _frame(self, master) -> tk.Frame:
        return tk.Frame(master, background=master.cget("background"))

    def _label(self, master, text, font, color=None, background=None, wrap=False) -> tk.Label:
        label = tk.Label(master, text=text, font=font, foreground=color or T.INK,
                         background=background or master.cget("background"), anchor="w", justify="left")
        if wrap:
            self._wrapped.append(label)
        return label

    def _combo(self, master, handler) -> ttk.Combobox:
        box = ttk.Combobox(master, state="readonly", font=T.FONT, width=14)
        box.bind("<<ComboboxSelected>>", handler)
        return box

    def _control(self, master, text, command, tip) -> FlatButton:
        button = FlatButton(master, text, command=command, padx=T.px(8))
        button.pack(side="left", padx=(0, T.px(8)))
        Tooltip(button, tip)
        return button

    def _rewrap(self, event) -> None:
        width = max(event.width - T.px(24), T.px(120))
        for label in self._wrapped:
            label.configure(wraplength=width)

    def _show_delay(self) -> None:
        self.delay_label.configure(text=f"{self.delay.get():.1f} с".replace(".", ","))

    @property
    def delay_ms(self) -> int:
        return int(self.delay.get() * 1000)

    @property
    def order(self) -> str:
        index = self.order_box.current()
        return ORDERS[index][0] if index >= 0 else BY_NAME

    # --- выбор алгоритма и вершин -----------------------------------------------

    def _on_algorithm(self, key: str) -> None:
        self.algorithm = key
        self._apply_algorithm()
        self.app.on_setup_changed()

    def set_algorithm(self, key: str) -> None:
        if key != self.algorithm:
            self.switch.set(key)
            self._on_algorithm(key)

    def _apply_algorithm(self) -> None:
        self.note.configure(text=NOTES[self.algorithm])
        path = self.algorithm == "dijkstra"
        for key, visible in (("target", path), ("order", not path)):
            for widget in self._rows[key]:
                if visible:
                    widget.grid()
                else:
                    widget.grid_remove()

    def refresh_vertices(self, graph) -> None:
        nodes = graph.ordered_nodes()
        self._ids = [node.id for node in nodes]
        names = [node.name for node in nodes]
        if self.start_id not in graph.nodes:
            self.start_id = self._ids[0] if self._ids else None
        if self.target_id not in graph.nodes:
            self.target_id = None
        state = "readonly" if nodes else "disabled"
        for box, node_id in ((self.start_box, self.start_id), (self.target_box, self.target_id)):
            box.configure(values=names, state=state)
            box.set(graph.nodes[node_id].name if node_id is not None else "")
        self.run_button.set_enabled(bool(nodes))

    def _pick(self, box) -> int | None:
        index = box.current()
        box.selection_clear()
        self.app.canvas.focus_set()
        return self._ids[index] if 0 <= index < len(self._ids) else None

    def _on_start(self, _event) -> None:
        self.start_id = self._pick(self.start_box)
        self.app.on_setup_changed()

    def _on_target(self, _event) -> None:
        self.target_id = self._pick(self.target_box)
        self.app.on_setup_changed()

    def _on_order(self, _event) -> None:
        self._pick(self.order_box)
        self.app.on_setup_changed()

    def set_start(self, node_id: int) -> None:
        self.start_id = node_id
        self.start_box.set(self.app.graph.nodes[node_id].name)

    def set_target(self, node_id: int) -> None:
        self.target_id = node_id
        self.target_box.set(self.app.graph.nodes[node_id].name)

    # --- шаги -----------------------------------------------------------------

    def _show_view(self, key: str) -> None:
        self.view_switch.set(key)
        shown, hidden = (self.table_frame, self.log_frame) if key == "table" else (self.log_frame, self.table_frame)
        hidden.pack_forget()
        shown.pack(fill="both", expand=True)
        if key == "log" and self.run:
            self.log.see(self.app.step_index)

    def show_run(self, run) -> None:
        self.run = run
        self.title.configure(text=run.title)
        columns = [f"c{i}" for i in range(len(run.headers))]
        self.table.configure(columns=columns)
        for i, (column, header) in enumerate(zip(columns, run.headers)):
            anchor = "w" if i == 0 else "center"
            self.table.heading(column, text=header, anchor=anchor)
            self.table.column(column, anchor=anchor, width=T.px(COLUMN_WIDTHS.get(header, 60)),
                              minwidth=T.px(32), stretch=True)
        self.log.delete(0, "end")
        for number, step in enumerate(run.steps, start=1):
            # Пробел шириной в цифру: номера шагов стоят ровным столбцом.
            padding = FIGURE_SPACE * (4 - len(str(number)))
            self.log.insert("end", f"{padding}{number}   {step.caption}")
        self.structure.pack(fill="x", pady=(T.px(8), 0))
        self.view_switch.pack(anchor="w", pady=(T.px(16), T.px(8)))
        self.views.pack(fill="both", expand=True)
        self._show_view(self.view_switch.value)
        for button in (self.first_button, self.prev_button, self.play_button,
                       self.next_button, self.last_button):
            button.set_enabled(True)

    def show_step(self, index: int) -> None:
        step = self.run.steps[index]
        last = len(self.run.steps) - 1
        self.counter.configure(text=f"Шаг {index + 1} из {last + 1}")
        self.caption.configure(text=step.caption)
        self.text.configure(text=step.text)
        self.structure.configure(text=step.structure)

        self.table.delete(*self.table.get_children())
        ids = [node.id for node in self.app.graph.ordered_nodes()]
        for node_id, row in zip(ids, step.table):
            state = step.nodes.get(node_id)
            self.table.insert("", "end", values=row, tags=(state,) if state else ())

        self.log.selection_clear(0, "end")
        self.log.selection_set(index)
        self.log.see(index)
        self.first_button.set_enabled(index > 0)
        self.prev_button.set_enabled(index > 0)
        self.next_button.set_enabled(index < last)
        self.last_button.set_enabled(index < last)

    def clear_run(self) -> None:
        self.run = None
        self.title.configure(text="Ход алгоритма")
        self.counter.configure(text="")
        self.caption.configure(text="Пошаговая демонстрация")
        self.text.configure(text=PLACEHOLDER)
        self.structure.configure(text="")
        self.table.delete(*self.table.get_children())
        self.log.delete(0, "end")
        for widget in (self.structure, self.view_switch, self.views):
            widget.pack_forget()
        for button in (self.first_button, self.prev_button, self.play_button,
                       self.next_button, self.last_button):
            button.set_enabled(False)
        self.set_playing(False)

    def set_playing(self, playing: bool) -> None:
        self.play_button.configure(text="Пауза" if playing else "Авто")

    def _on_log_select(self, _event) -> None:
        selection = self.log.curselection()
        if selection and self.run:
            self.app.stop_autoplay()
            self.app.show_step(selection[0])
