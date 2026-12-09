using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace GraphLab;

// Плоские кнопки, переключатель-сегменты, флажок, таблица и простые диалоги.

public enum ButtonKind { Default, Primary, Segment, Quiet }

/// <summary>Кнопка без системной рамки: цвета полностью под контролем темы.</summary>
public sealed class FlatButton : Border
{
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    private readonly TextBlock _label;
    private bool _enabled = true;
    private bool _active;
    private bool _hover;

    public FlatButton(string text, Action? command = null, ButtonKind kind = ButtonKind.Default,
                      Thickness? padding = null, string? tip = null)
    {
        Kind = kind;
        Command = command;
        _label = new TextBlock
        {
            Text = text,
            FontSize = T.FontSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Child = _label;
        Padding = padding ?? new Thickness(12, 4);
        // Рамка в 1 px есть у всех видов: так кнопки разных видов одной высоты.
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(kind == ButtonKind.Segment ? 4 : 5);
        if (tip is not null)
            ToolTip.SetTip(this, tip);
        PointerEntered += (_, _) => SetHover(true);
        PointerExited += (_, _) => SetHover(false);
        PointerPressed += (_, e) => e.Handled = true;
        PointerReleased += OnReleased;
        Paint();
    }

    public ButtonKind Kind { get; }
    public Action? Command { get; set; }

    public string Text
    {
        get => _label.Text ?? "";
        set => _label.Text = value;
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled)
                return;
            _enabled = value;
            Paint();
        }
    }

    public bool Active
    {
        get => _active;
        set
        {
            if (value == _active)
                return;
            _active = value;
            Paint();
        }
    }

    private void SetHover(bool hover)
    {
        _hover = hover;
        Paint();
    }

    /// <summary>Фон, текст и рамка для текущего состояния.</summary>
    private (IBrush Fill, IBrush Text, IBrush Line) Palette()
    {
        IBrush clear = Brushes.Transparent;
        switch (Kind)
        {
            case ButtonKind.Primary:
                if (!_enabled)
                    return (T.Pressed, T.White, T.Pressed);
                var fill = _hover ? T.AccentDark : T.Accent;
                return (fill, T.White, fill);
            case ButtonKind.Segment:
                if (_active)
                    return (T.White, T.Ink, T.Border);
                var segment = _hover && _enabled ? T.Border : clear;
                return (segment, T.InkSoft, segment);
            case ButtonKind.Quiet:
                if (!_enabled)
                    return (clear, T.Disabled, clear);
                var quiet = _hover ? T.Hover : clear;
                return (quiet, T.InkSoft, quiet);
            default:
                if (!_enabled)
                    return (T.Surface, T.Disabled, T.Border);
                return (_hover ? T.Hover : T.White, T.Ink, _hover ? T.Pressed : T.Border);
        }
    }

    private void Paint()
    {
        var (fill, text, line) = Palette();
        Background = fill;
        BorderBrush = line;
        _label.Foreground = text;
        Cursor = _enabled ? HandCursor : Cursor.Default;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left)
            return;
        var point = e.GetPosition(this);
        var inside = point.X >= 0 && point.Y >= 0 && point.X < Bounds.Width && point.Y < Bounds.Height;
        if (_enabled && inside)
            Command?.Invoke();
        e.Handled = true;
    }
}

/// <summary>Группа взаимоисключающих кнопок, как переключатель режимов.</summary>
public sealed class Segmented : Border
{
    private readonly Dictionary<string, FlatButton> _buttons = new();

    public Segmented(IEnumerable<(string Key, string Label)> options, Action<string>? command = null)
    {
        Command = command;
        Background = T.Hover; // дорожка
        Padding = new Thickness(2);
        CornerRadius = new CornerRadius(6);
        HorizontalAlignment = HorizontalAlignment.Left;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, label) in options)
        {
            var button = new FlatButton(label, () => Choose(key), ButtonKind.Segment, new Thickness(12, 4));
            _buttons[key] = button;
            row.Children.Add(button);
        }
        Child = row;
        Value = _buttons.Keys.First();
        Set(Value);
    }

    public Action<string>? Command { get; set; }
    public string Value { get; private set; }
    public IReadOnlyDictionary<string, FlatButton> Buttons => _buttons;

    private void Choose(string key)
    {
        Set(key);
        Command?.Invoke(key);
    }

    public void Set(string key)
    {
        Value = key;
        foreach (var (name, button) in _buttons)
            button.Active = name == key;
    }
}

/// <summary>Флажок с галочкой в цветах темы.</summary>
public sealed class FlatCheckBox : StackPanel
{
    private readonly Box _box;
    private bool _checked;

    public FlatCheckBox(string text, Action? command = null)
    {
        Command = command;
        Orientation = Orientation.Horizontal;
        Spacing = 8;
        Margin = new Thickness(4);
        Background = Brushes.Transparent; // ловит мышь и в промежутке между галочкой и текстом
        Cursor = new Cursor(StandardCursorType.Hand);
        _box = new Box { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        Children.Add(_box);
        Children.Add(T.Label(text));
        PointerEntered += (_, _) => _box.SetHover(true);
        PointerExited += (_, _) => _box.SetHover(false);
        PointerPressed += (_, e) => e.Handled = true;
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left)
                return;
            IsChecked = !IsChecked;
            Command?.Invoke();
        };
    }

    public Action? Command { get; set; }

    public bool IsChecked
    {
        get => _checked;
        set
        {
            _checked = value;
            _box.Checked = value;
        }
    }

    private sealed class Box : Control
    {
        private bool _hover;
        private bool _checked;

        public bool Checked
        {
            get => _checked;
            set
            {
                _checked = value;
                InvalidateVisual();
            }
        }

        public void SetHover(bool hover)
        {
            _hover = hover;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var size = Bounds.Width;
            IBrush fill, line;
            if (Checked)
                fill = line = _hover ? T.AccentDark : T.Accent;
            else
                (fill, line) = (T.White, _hover ? T.InkSoft : T.Muted);
            context.DrawRectangle(fill, new Pen(line, 1), new Rect(0.5, 0.5, size - 1, size - 1), 4, 4);
            if (!Checked)
                return;
            var tick = new StreamGeometry();
            using (var g = tick.Open())
            {
                g.BeginFigure(new Point(size * 0.26, size * 0.52), false);
                g.LineTo(new Point(size * 0.43, size * 0.69));
                g.LineTo(new Point(size * 0.75, size * 0.33));
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(T.White, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), tick);
        }
    }
}

public sealed record TableColumn(string Header, double Width, TextAlignment Align = TextAlignment.Center);

public sealed record TableRow(IReadOnlyList<string> Cells, IBrush? Background = null);

/// <summary>
/// Таблица только для чтения. Рисуется целиком сама: так строки можно красить
/// по состоянию вершин, а шапка остаётся на месте при прокрутке.
/// Ставится внутрь ScrollViewer.
/// </summary>
public sealed class PlainTable : Control
{
    private const double CellPadding = 8;

    private IReadOnlyList<TableColumn> _columns = [];
    private IReadOnlyList<TableRow> _rows = [];
    private ScrollViewer? _scroller;
    private int? _selected;

    public double RowHeight { get; init; } = 28;
    public double HeaderHeight { get; init; } = 28;
    public bool ShowHeader { get; init; } = true;
    /// <summary>Растягивать столбцы на всю ширину, как в боковой панели.</summary>
    public bool Stretch { get; init; }
    public Typeface Typeface { get; init; } = T.UiTypeface;
    public double FontSize { get; init; } = T.FontSizeSmall;
    public IBrush? Background { get; init; } = T.White;

    public event Action<int>? RowPressed;
    public event Action<int, int>? CellDoubleClicked;

    public int RowCount => _rows.Count;

    public int? SelectedRow
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    private double Top => ShowHeader ? HeaderHeight : 0;

    public void SetColumns(IReadOnlyList<TableColumn> columns)
    {
        _columns = columns;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetRows(IReadOnlyList<TableRow> rows)
    {
        _rows = rows;
        if (_selected >= rows.Count)
            _selected = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller is not null)
            _scroller.ScrollChanged += OnScrolled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_scroller is not null)
            _scroller.ScrollChanged -= OnScrolled;
        _scroller = null;
    }

    private void OnScrolled(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = Stretch ? 0 : _columns.Sum(c => c.Width);
        return new Size(width, Top + _rows.Count * RowHeight);
    }

    private List<double> Widths()
    {
        var widths = _columns.Select(c => c.Width).ToList();
        var total = widths.Sum();
        if (Stretch && total > 0 && Bounds.Width > total)
        {
            var scale = Bounds.Width / total;
            for (var i = 0; i < widths.Count; i++)
                widths[i] *= scale;
        }
        return widths;
    }

    public Rect CellRect(int row, int column)
    {
        var widths = Widths();
        var x = widths.Take(column).Sum();
        return new Rect(x, Top + row * RowHeight, widths[column], RowHeight);
    }

    public void ScrollToRow(int row)
    {
        if (row < 0 || row >= _rows.Count)
            return;
        // Строка не должна оказаться под закреплённой шапкой.
        this.BringIntoView(new Rect(0, row * RowHeight, Math.Max(1, Bounds.Width), RowHeight + Top));
    }

    private (int Row, int Column)? HitCell(Point point)
    {
        if (point.Y < Top + (_scroller?.Offset.Y ?? 0) && ShowHeader)
            return null;
        var row = (int)Math.Floor((point.Y - Top) / RowHeight);
        if (row < 0 || row >= _rows.Count)
            return null;
        var x = 0.0;
        var widths = Widths();
        for (var col = 0; col < widths.Count; col++)
        {
            if (point.X >= x && point.X < x + widths[col])
                return (row, col);
            x += widths[col];
        }
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || HitCell(e.GetPosition(this)) is not { } cell)
            return;
        if (e.ClickCount == 2)
            CellDoubleClicked?.Invoke(cell.Row, cell.Column);
        else
            RowPressed?.Invoke(cell.Row);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background is not null)
            context.FillRectangle(Background, bounds);
        var widths = Widths();
        var offset = _scroller?.Offset ?? default;
        var viewport = _scroller?.Viewport ?? Bounds.Size;

        var first = Math.Max(0, (int)Math.Floor((offset.Y - Top) / RowHeight));
        var last = Math.Min(_rows.Count - 1, (int)Math.Ceiling((offset.Y + viewport.Height) / RowHeight));
        for (var row = first; row <= last; row++)
        {
            var y = Top + row * RowHeight;
            var fill = row == _selected ? T.AccentSoft : _rows[row].Background;
            if (fill is not null)
                context.FillRectangle(fill, new Rect(0, y, bounds.Width, RowHeight));
            DrawCells(context, widths, _rows[row].Cells, y, RowHeight, T.Ink, offset.X, viewport.Width);
        }

        if (!ShowHeader)
            return;
        // Шапка рисуется поверх строк там, где сейчас верх видимой области.
        var top = offset.Y;
        context.FillRectangle(T.Bg, new Rect(0, top, Math.Max(bounds.Width, widths.Sum()), HeaderHeight));
        context.FillRectangle(T.Border, new Rect(0, top + HeaderHeight - 1, Math.Max(bounds.Width, widths.Sum()), 1));
        DrawCells(context, widths, _columns.Select(c => c.Header).ToList(), top, HeaderHeight, T.Muted,
                  offset.X, viewport.Width);
    }

    private void DrawCells(DrawingContext context, List<double> widths, IReadOnlyList<string> cells,
                           double y, double height, IBrush brush, double left, double visible)
    {
        var x = 0.0;
        for (var col = 0; col < widths.Count && col < cells.Count; col++)
        {
            var width = widths[col];
            if (x + width >= left && x <= left + visible && cells[col].Length > 0)
            {
                var text = T.Text(cells[col], Typeface, FontSize, brush);
                var inner = width - 2 * CellPadding;
                var tx = _columns[col].Align switch
                {
                    TextAlignment.Left => x + CellPadding,
                    TextAlignment.Right => x + width - CellPadding - text.Width,
                    _ => x + (width - text.Width) / 2,
                };
                if (text.Width > inner)
                    tx = x + CellPadding;
                using (context.PushClip(new Rect(x + CellPadding / 2, y, Math.Max(0, width - CellPadding), height)))
                    context.DrawText(text, new Point(tx, y + (height - text.Height) / 2));
            }
            x += width;
        }
    }
}

/// <summary>Окна-вопросы: в Avalonia нет готового MessageBox.</summary>
public static class Dialogs
{
    public static Task<bool?> AskYesNoCancel(Window owner, string text) =>
        Show(owner, text, [("Да", true, true), ("Нет", false, false), ("Отмена", null, false)]);

    public static async Task<bool> AskYesNo(Window owner, string text) =>
        await Show(owner, text, [("Да", true, true), ("Нет", false, false)]) == true;

    public static Task Error(Window owner, string text) => Show(owner, text, [("OK", true, true)]);

    private static Task<bool?> Show(Window owner, string text, (string Label, bool? Result, bool Primary)[] buttons)
    {
        var dialog = new Window
        {
            Title = MainWindow.AppName,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = T.Surface,
        };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };
        foreach (var (label, result, primary) in buttons)
        {
            var button = new FlatButton(label, () => dialog.Close(result),
                                        primary ? ButtonKind.Primary : ButtonKind.Default,
                                        new Thickness(16, 6)) { MinWidth = 80 };
            row.Children.Add(button);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24, 20),
            MaxWidth = 460,
            Children = { T.Label(text, wrap: true), row },
        };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                dialog.Close(buttons.Length > 1 ? buttons[^1].Result : buttons[0].Result);
            else if (e.Key == Key.Enter)
                dialog.Close(buttons[0].Result);
        };
        return dialog.ShowDialog<bool?>(owner);
    }
}
