"""Сохранение и загрузка графа: JSON с координатами и матрицы в CSV."""

from __future__ import annotations

import csv
import io
import json
import string

from .model import Graph, GraphError, format_number

# Значения ячейки матрицы смежности, которые означают «ребра нет».
NO_EDGE = {"", "0", "∞", "inf", "infinity", "-", "—", "x", "нет"}
MAX_MATRIX_SIZE = 60


def save_json(graph: Graph, path: str) -> None:
    with open(path, "w", encoding="utf-8") as file:
        json.dump(graph.to_dict(), file, ensure_ascii=False, indent=2)


def load_json(path: str) -> Graph:
    try:
        with open(path, encoding="utf-8") as file:
            data = json.load(file)
    except json.JSONDecodeError as exc:
        raise GraphError(f"Файл не похож на JSON: {exc.msg}, строка {exc.lineno}") from None
    if not isinstance(data, dict):
        raise GraphError("Неверная структура файла графа")
    return Graph.from_dict(data)


# --- CSV ------------------------------------------------------------------

def _csv_number(value: float) -> str:
    # Разделитель столбцов «;», поэтому дробную часть пишем через запятую,
    # как ждёт русский Excel.
    return format_number(value).replace(".", ",")


def _write_rows(path: str, rows: list[list[str]]) -> None:
    with open(path, "w", encoding="utf-8-sig", newline="") as file:
        csv.writer(file, delimiter=";").writerows(rows)


def export_adjacency_csv(graph: Graph, path: str) -> None:
    nodes, matrix = graph.adjacency_matrix()
    rows = [[""] + [node.name for node in nodes]]
    for node, line in zip(nodes, matrix):
        rows.append([node.name] + ["0" if w is None else _csv_number(w) for w in line])
    _write_rows(path, rows)


def incidence_label(graph: Graph, edge) -> str:
    arrow = "→" if graph.directed else "–"
    return f"{graph.nodes[edge.u].name}{arrow}{graph.nodes[edge.v].name}"


def export_incidence_csv(graph: Graph, path: str) -> None:
    nodes, edges, matrix = graph.incidence_matrix()
    rows = [[""] + [incidence_label(graph, edge) for edge in edges]]
    for node, line in zip(nodes, matrix):
        rows.append([node.name] + [str(value) for value in line])
    _write_rows(path, rows)


def _read_text(path: str) -> str:
    with open(path, "rb") as file:
        raw = file.read()
    for encoding in ("utf-8-sig", "cp1251"):
        try:
            return raw.decode(encoding)
        except UnicodeDecodeError:
            continue
    raise GraphError("Не удалось определить кодировку файла")


def _read_rows(text: str) -> list[list[str]]:
    try:
        dialect = csv.Sniffer().sniff(text[:4096], delimiters=";,\t")
        delimiter = dialect.delimiter
    except csv.Error:
        delimiter = ";" if ";" in text else ("\t" if "\t" in text else ",")
    rows = [[cell.strip() for cell in row] for row in csv.reader(io.StringIO(text), delimiter=delimiter)]
    rows = [row for row in rows if any(row)]
    # Строки, оканчивающиеся разделителем, дают лишний пустой столбец.
    while rows and all(len(row) > 1 and row[-1] == "" for row in rows):
        rows = [row[:-1] for row in rows]
    return rows


def _cell(text: str) -> float | None:
    cleaned = text.strip().lower().replace(",", ".")
    if cleaned in NO_EDGE:
        return None
    value = float(cleaned)
    return None if value == 0 else value


def _is_value(text: str) -> bool:
    try:
        _cell(text)
    except ValueError:
        return False
    return True


def parse_adjacency(text: str) -> Graph:
    """Разбирает матрицу смежности. Подписи строк и столбцов необязательны."""
    rows = _read_rows(text)
    if not rows:
        raise GraphError("Файл пуст")

    header = rows[0] if any(not _is_value(cell) for cell in rows[0]) else None
    body = rows[1:] if header else rows
    if not body:
        raise GraphError("В файле нет строк матрицы")

    row_names = None
    if all(row and not _is_value(row[0]) for row in body):
        row_names = [row[0] for row in body]
        body = [row[1:] for row in body]

    size = len(body)
    if size > MAX_MATRIX_SIZE:
        raise GraphError(f"Слишком большая матрица: не больше {MAX_MATRIX_SIZE} вершин")
    for number, row in enumerate(body, start=1):
        if len(row) != size:
            raise GraphError(
                f"Матрица должна быть квадратной: в строке {number} {len(row)} знач. вместо {size}"
            )

    if header:
        names = header[1:] if len(header) == size + 1 else header
        if len(names) != size:
            raise GraphError("Число подписей столбцов не совпадает с размером матрицы")
    elif row_names:
        names = row_names
    else:
        names = [_default_name(i) for i in range(size)]

    matrix: list[list[float | None]] = []
    for i, row in enumerate(body):
        line = []
        for j, cell in enumerate(row):
            try:
                value = _cell(cell)
            except ValueError:
                raise GraphError(f"Ячейка ({names[i]}, {names[j]}): «{cell}» — не число") from None
            if value is not None and value < 0:
                raise GraphError(f"Ячейка ({names[i]}, {names[j]}): вес не может быть отрицательным")
            line.append(None if i == j else value)
        matrix.append(line)

    directed = any(matrix[i][j] != matrix[j][i] for i in range(size) for j in range(size))
    return Graph.from_matrix(names, matrix, directed)


def import_adjacency_csv(path: str) -> Graph:
    return parse_adjacency(_read_text(path))


def _default_name(index: int) -> str:
    letters = string.ascii_uppercase
    return letters[index % 26] + (str(index // 26) if index >= 26 else "")
