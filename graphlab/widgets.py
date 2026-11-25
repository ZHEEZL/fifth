"""Плоские кнопки, переключатель-сегменты и всплывающие подсказки."""

from __future__ import annotations

import tkinter as tk

from . import theme as T


class FlatButton(tk.Label):
    """Кнопка без системной рамки: цвета полностью под контролем темы."""

    def __init__(self, master, text: str, command=None, kind: str = "default", **options) -> None:
        self.kind = kind
        self.command = command
        self.enabled = True
        self.active = False
        self._hover = False
        options.setdefault("font", T.FONT)
        options.setdefault("padx", T.px(12))
        options.setdefault("pady", T.px(4))
        # Рамка в 1 px есть у всех видов: так кнопки разных видов одной высоты.
        super().__init__(master, text=text, cursor="hand2", borderwidth=0, highlightthickness=1,
                         **options)
        self.bind("<Enter>", self._on_enter)
        self.bind("<Leave>", self._on_leave)
        self.bind("<ButtonRelease-1>", self._on_click)
        self._paint()

    def _palette(self) -> tuple[str, str, str]:
        """Фон, текст и рамка для текущего состояния."""
        parent_bg = self.master.cget("background")
        if self.kind == "primary":
            if not self.enabled:
                return T.PRESSED, T.WHITE, T.PRESSED
            fill = T.ACCENT_DARK if self._hover else T.ACCENT
            return fill, T.WHITE, fill
        if self.kind == "segment":
            if self.active:
                return T.WHITE, T.INK, T.BORDER
            fill = T.BORDER if self._hover and self.enabled else parent_bg
            return fill, T.INK_SOFT, fill
        if self.kind == "quiet":
            if not self.enabled:
                return parent_bg, T.DISABLED, parent_bg
            fill = T.HOVER if self._hover else parent_bg
            return fill, T.INK_SOFT, fill
        if not self.enabled:
            return T.SURFACE, T.DISABLED, T.BORDER
        return (T.HOVER if self._hover else T.WHITE), T.INK, (T.PRESSED if self._hover else T.BORDER)

    def _paint(self) -> None:
        background, foreground, border = self._palette()
        self.configure(background=background, foreground=foreground,
                       highlightbackground=border, highlightcolor=border,
                       cursor="hand2" if self.enabled else "arrow")

    def set_enabled(self, enabled: bool) -> None:
        if enabled != self.enabled:
            self.enabled = enabled
            self._paint()

    def set_active(self, active: bool) -> None:
        if active != self.active:
            self.active = active
            self._paint()

    def _on_enter(self, _event) -> None:
        self._hover = True
        self._paint()

    def _on_leave(self, _event) -> None:
        self._hover = False
        self._paint()

    def _on_click(self, event) -> None:
        inside = 0 <= event.x < self.winfo_width() and 0 <= event.y < self.winfo_height()
        if self.enabled and inside and self.command:
            self.command()


class Segmented(tk.Frame):
    """Группа взаимоисключающих кнопок, как переключатель режимов."""

    def __init__(self, master, options: list[tuple[str, str]], command=None, value: str | None = None) -> None:
        super().__init__(master, background=T.HOVER, padx=T.px(2), pady=T.px(2))  # дорожка
        self.command = command
        self.buttons: dict[str, FlatButton] = {}
        for key, label in options:
            button = FlatButton(self, label, command=lambda k=key: self._choose(k), kind="segment",
                                padx=T.px(12), pady=T.px(4))
            button.pack(side="left", fill="y")
            self.buttons[key] = button
        self.value = value or options[0][0]
        self.set(self.value)

    def _choose(self, key: str) -> None:
        self.set(key)
        if self.command:
            self.command(key)

    def set(self, key: str) -> None:
        self.value = key
        for name, button in self.buttons.items():
            button.set_active(name == key)


class CheckBox(tk.Frame):
    """Флажок с настоящей галочкой: в теме clam отмеченный флажок рисуется крестиком."""

    def __init__(self, master, text: str, variable: tk.BooleanVar, command=None) -> None:
        background = master.cget("background")
        super().__init__(master, background=background, cursor="hand2", padx=T.px(4), pady=T.px(4))
        size = T.px(16)
        self.variable = variable
        self.command = command
        self._hover = False
        self.box = tk.Canvas(self, width=size, height=size, background=background,
                             highlightthickness=0, borderwidth=0, cursor="hand2")
        self.box.pack(side="left")
        self.label = tk.Label(self, text=text, font=T.FONT, foreground=T.INK, background=background,
                              cursor="hand2")
        self.label.pack(side="left", padx=(T.px(8), 0))
        for widget in (self, self.box, self.label):
            widget.bind("<ButtonRelease-1>", self._toggle)
            widget.bind("<Enter>", lambda _e: self._set_hover(True))
            widget.bind("<Leave>", lambda _e: self._set_hover(False))
        variable.trace_add("write", lambda *_: self._paint())
        self._paint()

    def _set_hover(self, hover: bool) -> None:
        self._hover = hover
        self._paint()

    def _paint(self) -> None:
        canvas = self.box
        canvas.delete("all")
        size = int(canvas.cget("width"))
        checked = self.variable.get()
        if checked:
            fill = outline = T.ACCENT_DARK if self._hover else T.ACCENT
        else:
            fill, outline = T.WHITE, (T.INK_SOFT if self._hover else T.MUTED)
        rounded_rect(canvas, 1, 1, size - 1, size - 1, T.px(4), fill=fill, outline=outline,
                     width=max(1, T.px(1)))
        if checked:
            canvas.create_line(size * 0.26, size * 0.52, size * 0.43, size * 0.69, size * 0.75, size * 0.33,
                               fill=T.WHITE, width=max(2, T.px(2)), capstyle="round", joinstyle="round")

    def _toggle(self, _event) -> None:
        self.variable.set(not self.variable.get())
        if self.command:
            self.command()


class Tooltip:
    def __init__(self, widget: tk.Widget, text: str, delay: int = 550) -> None:
        self.widget = widget
        self.text = text
        self.delay = delay
        self._job = None
        self._tip = None
        widget.bind("<Enter>", self._schedule, add="+")
        widget.bind("<Leave>", self._hide, add="+")
        widget.bind("<ButtonPress>", self._hide, add="+")

    def _schedule(self, _event) -> None:
        self._cancel()
        self._job = self.widget.after(self.delay, self._show)

    def _cancel(self) -> None:
        if self._job:
            self.widget.after_cancel(self._job)
            self._job = None

    def _show(self) -> None:
        self._job = None
        x = self.widget.winfo_rootx()
        y = self.widget.winfo_rooty() + self.widget.winfo_height() + T.px(6)
        self._tip = tip = tk.Toplevel(self.widget)
        tip.wm_overrideredirect(True)
        tip.wm_geometry(f"+{x}+{y}")
        tk.Label(tip, text=self.text, font=T.FONT_SMALL, background=T.INK, foreground=T.WHITE,
                 padx=T.px(8), pady=T.px(4)).pack()

    def _hide(self, _event=None) -> None:
        self._cancel()
        if self._tip:
            self._tip.destroy()
            self._tip = None


def rounded_rect(canvas: tk.Canvas, x1, y1, x2, y2, radius, **options) -> int:
    radius = min(radius, (x2 - x1) / 2, (y2 - y1) / 2)
    points = [
        x1 + radius, y1, x2 - radius, y1, x2, y1, x2, y1 + radius,
        x2, y2 - radius, x2, y2, x2 - radius, y2, x1 + radius, y2,
        x1, y2, x1, y2 - radius, x1, y1 + radius, x1, y1,
    ]
    return canvas.create_polygon(points, smooth=True, **options)
