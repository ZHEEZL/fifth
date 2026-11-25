"""Запуск редактора графов: python main.py [файл.json|файл.csv]"""

import sys
import tkinter as tk

from graphlab import theme
from graphlab.app import App


def enable_dpi_awareness() -> None:
    if sys.platform != "win32":
        return
    try:
        import ctypes
        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except (AttributeError, OSError):
        pass


def main() -> None:
    enable_dpi_awareness()
    root = tk.Tk()
    theme.init(root)
    app = App(root)
    if len(sys.argv) > 1:
        root.after_idle(lambda: app.open_file(sys.argv[1]))
    root.mainloop()


if __name__ == "__main__":
    main()
