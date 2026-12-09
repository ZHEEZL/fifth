using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using GraphLab.Core;

namespace GraphLab;

/// <summary>
/// Тема: цвета, шрифты и размеры интерфейса.
///
/// Обвязка окна — нейтральная графитовая шкала: на неё смотрят долго, и цвет
/// должен оставаться за графом. Холст — лист тетради в клетку, а цвета состояний
/// вершин и рёбер работают как маркеры преподавателя: каждый что-то означает.
/// </summary>
public static class T
{
    private static IBrush B(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));

    // --- обвязка ---
    public static readonly IBrush Bg = B("#f4f4f5");        // подложка: дорожка переключателя, карточка шага
    public static readonly IBrush Surface = B("#fafafa");   // панели
    public static readonly IBrush White = B("#ffffff");     // поля, таблицы
    public static readonly IBrush Border = B("#e4e4e7");    // волосяная линия
    public static readonly IBrush Hover = B("#ececee");
    public static readonly IBrush Pressed = B("#d4d4d8");
    public static readonly IBrush Disabled = B("#a1a1aa");  // текст недоступных кнопок
    public static readonly IBrush Ink = B("#18181b");       // основной текст
    public static readonly IBrush InkSoft = B("#52525b");   // вторичный текст
    public static readonly IBrush Muted = B("#71717a");     // подписи и мета

    // --- синие чернила: единственный акцент обвязки ---
    public static readonly IBrush Accent = B("#2b5c8a");
    public static readonly IBrush AccentDark = B("#214a70");
    public static readonly IBrush AccentSoft = B("#e3ebf4");
    public static readonly IBrush Danger = B("#b4362a");

    // --- холст ---
    public static readonly IBrush Canvas = B("#fdfcf9");
    public static readonly IBrush Grid = B("#e6ebf1");
    public static readonly IBrush NodeFill = B("#ffffff");
    public static readonly IBrush NodeLine = B("#1d2633");
    public static readonly IBrush Edge = B("#5b6372");
    public static readonly IBrush EdgeDim = B("#cfd3da");

    public static (IBrush Fill, IBrush Line) NodeColors(NodeState state) => state switch
    {
        NodeState.Frontier => (B("#dbe7f3"), Accent),
        NodeState.Current => (B("#f6c453"), B("#8a5a00")),
        NodeState.Visited => (B("#d3ead8"), B("#2f6b40")),
        _ => (B("#f4cfc6"), B("#a8392a")),
    };

    public static IBrush EdgeColor(EdgeState state) => state switch
    {
        EdgeState.Examine => B("#d98a12"),
        EdgeState.Tree => B("#2f6b40"),
        _ => B("#c0432c"),
    };

    /// <summary>Те же маркеры, но бледнее: строки таблицы не должны спорить с холстом.</summary>
    public static IBrush RowTint(NodeState state) => state switch
    {
        NodeState.Frontier => B("#eef3f9"),
        NodeState.Current => B("#fdf2d6"),
        NodeState.Visited => B("#e9f4ec"),
        _ => B("#fbe8e3"),
    };

    public const double NodeR = 20;
    public const double GridStep = 24;

    // --- шрифты: размеры в пикселях, как 10 pt и 9 pt при 96 dpi ---
    public const double FontSize = 13.3;
    public const double FontSizeSmall = 12;
    public const double FontSizeTitle = 14.6;

    public static readonly FontFamily UiFont = new("Segoe UI, Helvetica Neue, DejaVu Sans, Inter, $Default");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace, $Default");

    public static readonly Typeface UiTypeface = new(UiFont);
    public static readonly Typeface BoldTypeface = new(UiFont, FontStyle.Normal, FontWeight.SemiBold);
    public static readonly Typeface MonoTypeface = new(MonoFont);

    public static FormattedText Text(string text, Typeface typeface, double size, IBrush brush) =>
        new(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);

    public static void Apply(Application app)
    {
        app.Resources["ContentControlThemeFontFamily"] = UiFont;
        app.Resources["ControlContentThemeFontSize"] = FontSize;
        // Акцент Fluent — те же синие чернила: выделение, фокус, ползунок.
        app.Resources["SystemAccentColor"] = Color.Parse("#2b5c8a");
        app.Resources["SystemAccentColorDark1"] = Color.Parse("#214a70");
        app.Resources["SystemAccentColorLight1"] = Color.Parse("#3a6f9f");
    }

    public static TextBlock Label(string text, double size = FontSize, IBrush? color = null,
                                  bool bold = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = color ?? Ink,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
    };

    /// <summary>Волосяная линия: горизонтальная или вертикальная.</summary>
    public static Control Rule(bool vertical = false) => new Avalonia.Controls.Border
    {
        Background = Border,
        Height = vertical ? double.NaN : 1,
        Width = vertical ? 1 : double.NaN,
    };
}
