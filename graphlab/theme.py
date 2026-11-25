"""Цвета, шрифты и размеры интерфейса.

Обвязка окна — нейтральная графитовая шкала: на неё смотрят долго, и цвет
должен оставаться за графом. Холст — лист тетради в клетку, а цвета состояний
вершин и рёбер работают как маркеры преподавателя: каждый что-то означает.
"""

from __future__ import annotations

import tkinter as tk
from tkinter import font as tkfont
from tkinter import ttk

S = 1.0  # масштаб под DPI экрана, задаётся в init()

# --- обвязка ---
BG = "#f4f4f5"         # подложка: дорожка переключателя, карточка шага
SURFACE = "#fafafa"    # панели
WHITE = "#ffffff"      # поля, таблицы
BORDER = "#e4e4e7"     # волосяная линия
HOVER = "#ececee"
PRESSED = "#d4d4d8"
DISABLED = "#a1a1aa"   # текст недоступных кнопок
INK = "#18181b"        # основной текст
INK_SOFT = "#52525b"   # вторичный текст
MUTED = "#71717a"      # подписи и мета

# --- синие чернила: единственный акцент обвязки ---
ACCENT = "#2b5c8a"
ACCENT_DARK = "#214a70"
ACCENT_SOFT = "#e3ebf4"
DANGER = "#b4362a"

# --- холст ---
CANVAS = "#fdfcf9"
GRID = "#e6ebf1"
NODE_FILL = "#ffffff"
NODE_LINE = "#1d2633"
EDGE = "#5b6372"
EDGE_DIM = "#cfd3da"

NODE_STATES = {
    "frontier": ("#dbe7f3", ACCENT),
    "current": ("#f6c453", "#8a5a00"),
    "visited": ("#d3ead8", "#2f6b40"),
    "path": ("#f4cfc6", "#a8392a"),
}
EDGE_STATES = {
    "examine": "#d98a12",
    "tree": "#2f6b40",
    "path": "#c0432c",
}
# Те же маркеры, но бледнее: строки таблицы не должны спорить с холстом.
ROW_TINTS = {
    "frontier": "#eef3f9",
    "current": "#fdf2d6",
    "visited": "#e9f4ec",
    "path": "#fbe8e3",
}

NODE_R = 20
GRID_STEP = 24

FONT: tkfont.Font
FONT_SMALL: tkfont.Font
FONT_BOLD: tkfont.Font
FONT_TITLE: tkfont.Font
FONT_NODE: tkfont.Font
FONT_MONO: tkfont.Font
FONT_MONO_SMALL: tkfont.Font


def px(value: float) -> int:
    return int(round(value * S))


def init(root: tk.Tk) -> None:
    global S, FONT, FONT_SMALL, FONT_BOLD, FONT_TITLE, FONT_NODE, FONT_MONO, FONT_MONO_SMALL
    S = max(1.0, root.winfo_fpixels("1i") / 96)
    families = set(tkfont.families(root))
    ui = next((f for f in ("Segoe UI", "Helvetica Neue", "DejaVu Sans") if f in families), "TkDefaultFont")
    ui_bold = "Segoe UI Semibold" if "Segoe UI Semibold" in families else ui
    mono = next((f for f in ("Cascadia Mono", "Consolas", "DejaVu Sans Mono") if f in families), "TkFixedFont")
    FONT = tkfont.Font(root, family=ui, size=10)
    FONT_SMALL = tkfont.Font(root, family=ui, size=9)
    FONT_BOLD = tkfont.Font(root, family=ui_bold, size=10)
    FONT_TITLE = tkfont.Font(root, family=ui_bold, size=11)
    FONT_NODE = tkfont.Font(root, family=ui_bold, size=10)
    FONT_MONO = tkfont.Font(root, family=mono, size=10)
    FONT_MONO_SMALL = tkfont.Font(root, family=mono, size=9)
    _style(root)


def _style(root: tk.Tk) -> None:
    style = ttk.Style(root)
    style.theme_use("clam")
    style.configure(".", background=SURFACE, foreground=INK, font=FONT, bordercolor=BORDER,
                    lightcolor=SURFACE, darkcolor=SURFACE, troughcolor=BG, focuscolor=ACCENT,
                    selectbackground=ACCENT_SOFT, selectforeground=INK)

    style.configure("TCombobox", fieldbackground=WHITE, background=SURFACE, foreground=INK,
                    arrowcolor=MUTED, bordercolor=BORDER, lightcolor=WHITE, darkcolor=WHITE,
                    padding=(px(8), px(4)), arrowsize=px(12))
    style.map("TCombobox",
              fieldbackground=[("disabled", BG), ("readonly", WHITE)],
              foreground=[("disabled", MUTED)],
              bordercolor=[("focus", ACCENT), ("hover", PRESSED)],
              background=[("active", HOVER)],
              arrowcolor=[("hover", INK_SOFT)],
              selectbackground=[("readonly", WHITE)],
              selectforeground=[("readonly", INK)])
    root.option_add("*TCombobox*Listbox.font", FONT)
    root.option_add("*TCombobox*Listbox.background", WHITE)
    root.option_add("*TCombobox*Listbox.foreground", INK)
    root.option_add("*TCombobox*Listbox.selectBackground", ACCENT_SOFT)
    root.option_add("*TCombobox*Listbox.selectForeground", INK)
    root.option_add("*TCombobox*Listbox.borderWidth", 0)

    style.configure("TCheckbutton", background=SURFACE, foreground=INK, font=FONT,
                    indicatorsize=px(14), indicatorbackground=WHITE, indicatorforeground=WHITE,
                    upperbordercolor=MUTED, lowerbordercolor=MUTED, indicatormargin=(0, 0, px(8), 0),
                    padding=(px(4), px(4)))
    style.map("TCheckbutton",
              background=[("active", SURFACE)],
              indicatorbackground=[("selected", ACCENT), ("active", HOVER)],
              upperbordercolor=[("selected", ACCENT)], lowerbordercolor=[("selected", ACCENT)])

    style.configure("Treeview", background=WHITE, fieldbackground=WHITE, foreground=INK,
                    rowheight=px(28), font=FONT_SMALL, bordercolor=BORDER, borderwidth=0,
                    lightcolor=BORDER, darkcolor=BORDER)
    style.map("Treeview", background=[("selected", ACCENT_SOFT)], foreground=[("selected", INK)])
    style.configure("Treeview.Heading", background=BG, foreground=MUTED, font=FONT_SMALL,
                    relief="flat", bordercolor=BORDER, lightcolor=BG, darkcolor=BG,
                    padding=(px(8), px(4)))
    style.map("Treeview.Heading", background=[("active", HOVER)])

    for orient in ("Vertical", "Horizontal"):
        style.configure(f"{orient}.TScrollbar", background=HOVER, troughcolor=SURFACE,
                        bordercolor=SURFACE, lightcolor=HOVER, darkcolor=HOVER,
                        arrowcolor=MUTED, gripcount=0, arrowsize=px(12))
        style.map(f"{orient}.TScrollbar", background=[("active", PRESSED)])

    style.configure("Horizontal.TScale", background=ACCENT, troughcolor=BORDER, bordercolor=SURFACE,
                    lightcolor=ACCENT, darkcolor=ACCENT, gripcount=0, sliderlength=px(16),
                    sliderthickness=px(16), sliderrelief="flat", troughrelief="flat")
    style.map("Horizontal.TScale", background=[("active", ACCENT_DARK)],
              lightcolor=[("active", ACCENT_DARK)], darkcolor=[("active", ACCENT_DARK)])

    style.configure("TNotebook", background=BG, borderwidth=0, tabmargins=(px(12), px(8), px(12), 0))
    style.configure("TNotebook.Tab", padding=(px(16), px(8)), background=BG, foreground=INK_SOFT,
                    bordercolor=BORDER, lightcolor=BG, darkcolor=BORDER)
    style.map("TNotebook.Tab", background=[("selected", SURFACE)], foreground=[("selected", INK)],
              lightcolor=[("selected", SURFACE)])
