# Редактор графов

Редактор взвешенных графов с пошаговой демонстрацией алгоритмов: обход в ширину,
обход в глубину и алгоритм Дейкстры. Написан на C# (.NET 10), интерфейс — Avalonia,
работает на Windows, Linux и macOS.

## Запуск

```
dotnet run --project src/GraphLab
dotnet run --project src/GraphLab -- examples/sample.json
```

Можно открыть граф в JSON или матрицу смежности в CSV (`examples/lecture-matrix.csv`).

## Тесты

```
dotnet test
```

## Устройство

- `src/GraphLab.Core` — модель графа, алгоритмы с записью каждого шага, чтение и запись файлов.
  Без зависимостей от интерфейса.
- `src/GraphLab` — окно редактора на Avalonia: холст, боковая панель с ходом алгоритма,
  окно матриц смежности и инцидентности.
- `tests/GraphLab.Tests` — тесты ядра (xUnit).
