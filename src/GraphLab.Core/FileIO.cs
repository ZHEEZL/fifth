using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GraphLab.Core;

/// <summary>Сохранение и загрузка графа: JSON с координатами и матрицы в CSV.</summary>
public static class FileIO
{
    /// <summary>Значения ячейки матрицы смежности, которые означают «ребра нет».</summary>
    public static readonly IReadOnlySet<string> NoEdge =
        new HashSet<string> { "", "0", "∞", "inf", "infinity", "-", "—", "x", "нет" };

    public const int MaxMatrixSize = 60;

    private static readonly UTF8Encoding Utf8Strict = new(false, true);
    private static readonly UTF8Encoding Utf8Bom = new(true);

    // --- JSON -----------------------------------------------------------------

    public static string ToJson(Graph graph)
    {
        var data = graph.ToData();
        var root = new JsonObject
        {
            ["format"] = "graph",
            ["version"] = 1,
            ["directed"] = data.Directed,
            ["nodes"] = new JsonArray(data.Nodes.Select(n => (JsonNode)new JsonObject
            {
                ["id"] = n.Id, ["name"] = n.Name, ["x"] = n.X, ["y"] = n.Y,
            }).ToArray()),
            ["edges"] = new JsonArray(data.Edges.Select(e => (JsonNode)new JsonObject
            {
                ["from"] = e.From, ["to"] = e.To, ["weight"] = e.Weight,
            }).ToArray()),
        };
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // кириллица остаётся читаемой
        };
        return root.ToJsonString(options);
    }

    public static Graph FromJson(string text)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException exc)
        {
            throw new GraphError($"Файл не похож на JSON: ошибка в строке {(exc.LineNumber ?? 0) + 1}");
        }
        if (root is not JsonObject obj)
            throw new GraphError("Неверная структура файла графа");

        GraphData data;
        try
        {
            var directed = obj["directed"] is JsonValue flag && flag.TryGetValue<bool>(out var value) && value;
            var nodes = Items(obj, "nodes").Select(item => new NodeData(
                Int(item, "id"), Text(item, "name"), Number(item, "x"), Number(item, "y"))).ToList();
            var edges = Items(obj, "edges").Select(item => new EdgeData(
                Int(item, "from"), Int(item, "to"), Number(item, "weight"))).ToList();
            data = new GraphData(directed, nodes, edges);
        }
        catch (Exception exc) when (exc is FormatException or InvalidOperationException or KeyNotFoundException)
        {
            throw new GraphError($"Неверная структура файла графа ({exc.Message})");
        }
        return Graph.FromData(data);
    }

    private static IEnumerable<JsonObject> Items(JsonObject obj, string key) =>
        obj[key] is JsonArray array
            ? array.Select(item => item as JsonObject ?? throw new FormatException($"в «{key}» не объект"))
            : throw new KeyNotFoundException($"нет списка «{key}»");

    private static JsonNode Field(JsonObject obj, string key) =>
        obj[key] ?? throw new KeyNotFoundException($"нет поля «{key}»");

    private static double Number(JsonObject obj, string key)
    {
        var node = Field(obj, key);
        if (node is JsonValue value)
        {
            if (value.TryGetValue<double>(out var number))
                return number;
            if (value.TryGetValue<string>(out var text) && Numbers.TryParse(text, out number))
                return number;
        }
        throw new FormatException($"«{key}» — не число");
    }

    private static int Int(JsonObject obj, string key)
    {
        var number = Number(obj, key);
        if (number != Math.Floor(number) || Math.Abs(number) > int.MaxValue)
            throw new FormatException($"«{key}» — не целое число");
        return (int)number;
    }

    private static string Text(JsonObject obj, string key) => Field(obj, key) switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        var other => other.ToJsonString(),
    };

    public static void SaveJson(Graph graph, string path) =>
        File.WriteAllText(path, ToJson(graph), new UTF8Encoding(false));

    public static Graph LoadJson(string path) => FromJson(File.ReadAllText(path, Encoding.UTF8));

    // --- CSV ------------------------------------------------------------------

    // Разделитель столбцов «;», поэтому дробную часть пишем через запятую,
    // как ждёт русский Excel.
    private static string CsvNumber(double value) => Numbers.Format(value).Replace(".", ",");

    private static string CsvField(string cell) =>
        cell.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;

    public static string ToCsv(IEnumerable<IEnumerable<string>> rows)
    {
        var builder = new StringBuilder();
        foreach (var row in rows)
            builder.Append(string.Join(";", row.Select(CsvField))).Append("\r\n");
        return builder.ToString();
    }

    private static void WriteRows(string path, IEnumerable<IEnumerable<string>> rows) =>
        File.WriteAllText(path, ToCsv(rows), Utf8Bom);

    public static List<List<string>> AdjacencyRows(Graph graph)
    {
        var (nodes, matrix) = graph.AdjacencyMatrix();
        List<List<string>> rows = [["", .. nodes.Select(n => n.Name)]];
        for (var i = 0; i < nodes.Count; i++)
        {
            var row = new List<string> { nodes[i].Name };
            for (var j = 0; j < nodes.Count; j++)
                row.Add(matrix[i, j] is { } w ? CsvNumber(w) : "0");
            rows.Add(row);
        }
        return rows;
    }

    public static string IncidenceLabel(Graph graph, Edge edge) =>
        $"{graph.Nodes[edge.U].Name}{(graph.Directed ? "→" : "–")}{graph.Nodes[edge.V].Name}";

    public static List<List<string>> IncidenceRows(Graph graph)
    {
        var (nodes, edges, matrix) = graph.IncidenceMatrix();
        List<List<string>> rows = [["", .. edges.Select(e => IncidenceLabel(graph, e))]];
        for (var i = 0; i < nodes.Count; i++)
        {
            var row = new List<string> { nodes[i].Name };
            for (var j = 0; j < edges.Count; j++)
                row.Add(matrix[i, j].ToString());
            rows.Add(row);
        }
        return rows;
    }

    public static void ExportAdjacencyCsv(Graph graph, string path) => WriteRows(path, AdjacencyRows(graph));

    public static void ExportIncidenceCsv(Graph graph, string path) => WriteRows(path, IncidenceRows(graph));

    private static string ReadText(string path)
    {
        var raw = File.ReadAllBytes(path);
        try
        {
            var text = Utf8Strict.GetString(raw);
            return text.StartsWith('﻿') ? text[1..] : text;
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1251).GetString(raw);
        }
    }

    /// <summary>Разбирает CSV с заданным разделителем; кавычки — как в Excel.</summary>
    private static List<List<string>> SplitCsv(string text, char delimiter)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                    quoted = false;
                else
                    cell.Append(c);
            }
            else if (c == '"' && cell.ToString().Trim().Length == 0)
                quoted = true;
            else if (c == delimiter)
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];
            }
            else
                cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>
    /// Угадывает разделитель: тот, при котором все строки получаются одной длины.
    /// «;» проверяется первым — в нём дробная запятая не мешает.
    /// </summary>
    private static char GuessDelimiter(string text)
    {
        foreach (var candidate in new[] { ';', '\t', ',' })
        {
            var lengths = SplitCsv(text, candidate)
                .Where(row => row.Any(cell => cell.Trim().Length > 0))
                .Select(row => row.Count)
                .Distinct()
                .ToList();
            if (lengths.Count == 1 && lengths[0] > 1)
                return candidate;
        }
        return text.Contains(';') ? ';' : text.Contains('\t') ? '\t' : ',';
    }

    private static List<List<string>> ReadRows(string text)
    {
        var rows = SplitCsv(text, GuessDelimiter(text))
            .Select(row => row.Select(cell => cell.Trim()).ToList())
            .Where(row => row.Any(cell => cell.Length > 0))
            .ToList();
        // Строки, оканчивающиеся разделителем, дают лишний пустой столбец.
        while (rows.Count > 0 && rows.All(row => row.Count > 1 && row[^1].Length == 0))
            rows = rows.Select(row => row[..^1]).ToList();
        return rows;
    }

    /// <summary>Значение ячейки: вес или null, если ребра нет. FormatException — если это не число.</summary>
    private static double? Cell(string text)
    {
        var cleaned = text.Trim().ToLowerInvariant().Replace(",", ".");
        if (NoEdge.Contains(cleaned))
            return null;
        if (!Numbers.TryParse(cleaned, out var value))
            throw new FormatException();
        return value == 0 ? null : value;
    }

    private static bool IsValue(string text)
    {
        try
        {
            Cell(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Разбирает матрицу смежности. Подписи строк и столбцов необязательны.</summary>
    public static Graph ParseAdjacency(string text)
    {
        var rows = ReadRows(text);
        if (rows.Count == 0)
            throw new GraphError("Файл пуст");

        var header = rows[0].Any(cell => !IsValue(cell)) ? rows[0] : null;
        var body = header is null ? rows : rows.Skip(1).ToList();
        if (body.Count == 0)
            throw new GraphError("В файле нет строк матрицы");

        List<string>? rowNames = null;
        if (body.All(row => row.Count > 0 && !IsValue(row[0])))
        {
            rowNames = body.Select(row => row[0]).ToList();
            body = body.Select(row => row[1..]).ToList();
        }

        var size = body.Count;
        if (size > MaxMatrixSize)
            throw new GraphError($"Слишком большая матрица: не больше {MaxMatrixSize} вершин");
        for (var number = 1; number <= size; number++)
        {
            var length = body[number - 1].Count;
            if (length != size)
                throw new GraphError(
                    $"Матрица должна быть квадратной: в строке {number} {length} знач. вместо {size}");
        }

        List<string> names;
        if (header is not null)
        {
            names = header.Count == size + 1 ? header[1..] : header;
            if (names.Count != size)
                throw new GraphError("Число подписей столбцов не совпадает с размером матрицы");
        }
        else
        {
            names = rowNames ?? Enumerable.Range(0, size).Select(DefaultName).ToList();
        }

        var matrix = new double?[size, size];
        for (var i = 0; i < size; i++)
        {
            for (var j = 0; j < size; j++)
            {
                var cell = body[i][j];
                double? value;
                try
                {
                    value = Cell(cell);
                }
                catch (FormatException)
                {
                    throw new GraphError($"Ячейка ({names[i]}, {names[j]}): «{cell}» — не число");
                }
                if (value < 0)
                    throw new GraphError($"Ячейка ({names[i]}, {names[j]}): вес не может быть отрицательным");
                matrix[i, j] = i == j ? null : value;
            }
        }

        var directed = false;
        for (var i = 0; i < size && !directed; i++)
            for (var j = 0; j < size && !directed; j++)
                directed = !Nullable.Equals(matrix[i, j], matrix[j, i]);
        return Graph.FromMatrix(names, matrix, directed);
    }

    public static Graph ImportAdjacencyCsv(string path) => ParseAdjacency(ReadText(path));

    private static string DefaultName(int index) =>
        (char)('A' + index % 26) + (index >= 26 ? (index / 26).ToString() : "");
}
