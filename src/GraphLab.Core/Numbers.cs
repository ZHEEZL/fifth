using System.Globalization;

namespace GraphLab.Core;

/// <summary>Разбор и вывод чисел так, как их видит пользователь.</summary>
public static class Numbers
{
    /// <summary>Число без лишних нулей: 3, 2.5, ∞.</summary>
    public static string Format(double value)
    {
        if (double.IsInfinity(value))
            return "∞";
        if (Math.Floor(value) == value && Math.Abs(value) < 1e21)
            return value.ToString("0", CultureInfo.InvariantCulture);
        return value.ToString("G6", CultureInfo.InvariantCulture).Replace("E", "e");
    }

    /// <summary>
    /// Разбирает число с точкой: «2.5», «1e3», «inf», «nan». Запятую заменяет вызывающий код.
    /// </summary>
    public static bool TryParse(string text, out double value)
    {
        var s = text.Trim().Replace("_", "");
        switch (s.ToLowerInvariant().TrimStart('+'))
        {
            case "inf":
            case "infinity":
                value = s.StartsWith('-') ? double.NegativeInfinity : double.PositiveInfinity;
                return true;
            case "-inf":
            case "-infinity":
                value = double.NegativeInfinity;
                return true;
            case "nan":
            case "-nan":
                value = double.NaN;
                return true;
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
