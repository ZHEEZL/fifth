"""Окно с матрицами смежности и инцидентности."""

from __future__ import annotations

import tkinter as tk
from tkinter import ttk

from . import theme as T
from .fileio import incidence_label
from .model import format_number
from .widgets import FlatButton

ADJACENCY_NOTE = ("Двойной щелчок по ячейке меняет вес ребра. "
                  "Пустое значение или 0 — ребра нет.")


class MatrixWindow(tk.Toplevel):
    def __init__(self, app) -> None:
        super().__init__(app.root)
        self.app = app
        self.title("Матрицы графа")
        self.configure(background=T.BG)
        self.geometry(f"{T.px(760)}x{T.px(480)}")
        self.minsize(T.px(420), T.px(260))
        self.protocol("WM_DELETE_WINDOW", self.close)
        self.bind("<Escape>", lambda _e: self.close())
        self._editor = None

        self.tabs = ttk.Notebook(self)
        self.tabs.pack(fill="both", expand=True)
        self.adjacency = self._table("Матрица смежности")
        self.incidence = self._table("Матрица инцидентности")
        self.adjacency.bind("<Double-Button-1>", self._edit_cell)
        self.tabs.bind("<<NotebookTabChanged>>", lambda _e: self._update_note())

        bottom = tk.Frame(self, background=T.BG, padx=T.px(16), pady=T.px(12))
        bottom.pack(fill="x")
        self.note = tk.Label(bottom, text="", font=T.FONT_SMALL, foreground=T.MUTED, background=T.BG,
                             anchor="w", justify="left")
        self.note.pack(side="left", fill="x", expand=True)
        FlatButton(bottom, "Сохранить в CSV…", command=self._export).pack(side="right")
        self.refresh()

    def _table(self, title: str) -> ttk.Treeview:
        frame = tk.Frame(self.tabs, background=T.SURFACE, padx=T.px(12), pady=T.px(12))
        self.tabs.add(frame, text=title)
        tree = ttk.Treeview(frame, show="headings", selectmode="none")
        vertical = ttk.Scrollbar(frame, orient="vertical", command=tree.yview)
        horizontal = ttk.Scrollbar(frame, orient="horizontal", command=tree.xview)
        tree.configure(yscrollcommand=vertical.set, xscrollcommand=horizontal.set)
        tree.grid(row=0, column=0, sticky="nsew")
        vertical.grid(row=0, column=1, sticky="ns")
        horizontal.grid(row=1, column=0, sticky="ew")
        frame.rowconfigure(0, weight=1)
        frame.columnconfigure(0, weight=1)
        tree.tag_configure("odd", background=T.SURFACE)
        return tree

    def _fill(self, tree: ttk.Treeview, headers: list[tuple[str, str]], rows: list[tuple[str, list[str]]]) -> None:
        columns = ["name"] + [key for key, _ in headers]
        tree.delete(*tree.get_children())
        tree.configure(columns=columns)
        tree.heading("name", text="")
        tree.column("name", width=T.px(72), minwidth=T.px(48), anchor="w", stretch=False)
        for key, text in headers:
            tree.heading(key, text=text, anchor="center")
            width = max(T.px(56), T.FONT_SMALL.measure(text) + T.px(16))
            tree.column(key, width=width, minwidth=T.px(40), anchor="center", stretch=False)
        for index, (iid, values) in enumerate(rows):
            tree.insert("", "end", iid=iid, values=values, tags=("odd",) if index % 2 else ())

    def refresh(self) -> None:
        self._close_editor()
        graph = self.app.graph
        nodes, matrix = graph.adjacency_matrix()
        self._fill(
            self.adjacency,
            [(f"n{node.id}", node.name) for node in nodes],
            [(f"n{node.id}", [node.name] + ["0" if w is None else format_number(w) for w in line])
             for node, line in zip(nodes, matrix)],
        )
        nodes, edges, matrix = graph.incidence_matrix()
        self._fill(
            self.incidence,
            [(f"e{edge.id}", incidence_label(graph, edge)) for edge in edges],
            [(f"n{node.id}", [node.name] + [str(v) for v in line]) for node, line in zip(nodes, matrix)],
        )
        self._update_note()

    def _update_note(self, error: str | None = None) -> None:
        if error:
            self.note.configure(text=error, foreground=T.DANGER)
            return
        if self.tabs.index("current") == 0:
            text = ADJACENCY_NOTE
        elif self.app.graph.directed:
            text = "1 — дуга выходит из вершины, −1 — входит в неё, 0 — не инцидентна"
        else:
            text = "1 — вершина является концом ребра, 0 — нет"
        self.note.configure(text=text, foreground=T.MUTED)

    def _export(self) -> None:
        if self.tabs.index("current") == 0:
            self.app.export_adjacency(parent=self)
        else:
            self.app.export_incidence(parent=self)

    def _edit_cell(self, event) -> None:
        tree = self.adjacency
        if tree.identify("region", event.x, event.y) != "cell":
            return
        row = tree.identify_row(event.y)
        column = tree.identify_column(event.x)
        index = int(column[1:]) - 1
        if not row or index <= 0:
            return
        key = tree["columns"][index]
        bbox = tree.bbox(row, column)
        if not bbox:
            return
        self._close_editor()
        x, y, width, height = bbox
        entry = tk.Entry(tree, font=T.FONT_SMALL, justify="center", relief="flat", borderwidth=0,
                         highlightthickness=max(1, round(2 * T.S)), highlightcolor=T.ACCENT,
                         highlightbackground=T.ACCENT, background=T.WHITE, foreground=T.INK)
        value = tree.set(row, key)
        entry.insert(0, "" if value == "0" else value)
        entry.select_range(0, "end")
        entry.place(x=x, y=y, width=width, height=height)
        entry.focus_set()
        self._editor = entry
        source, target = int(row[1:]), int(key[1:])

        def commit(_event=None):
            if self._editor is not entry:
                return "break"
            error = self.app.set_matrix_cell(source, target, entry.get())
            self._close_editor()
            if error:
                self._update_note(error)
            return "break"

        entry.bind("<Return>", commit)
        entry.bind("<KP_Enter>", commit)
        entry.bind("<FocusOut>", commit)
        entry.bind("<Escape>", lambda _e: self._close_editor() or "break")

    def _close_editor(self) -> None:
        entry, self._editor = self._editor, None
        if entry is not None:
            entry.destroy()

    def close(self) -> None:
        self.app.matrix_window = None
        self.destroy()
