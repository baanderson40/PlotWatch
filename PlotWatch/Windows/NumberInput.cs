using System.Globalization;

namespace PlotWatch.Windows;

/// <summary>Pure parsing for number fields: only digits are read, and the result is clamped.</summary>
public static class NumberInput
{
    /// <summary>
    /// Read the digits in <paramref name="text"/> (so "5,000,000" or "5 000" work) and clamp the result to
    /// <paramref name="min"/>–<paramref name="max"/>. Text without digits gives <paramref name="min"/>.
    /// </summary>
    public static int Parse(string? text, int min, int max)
    {
        if (string.IsNullOrEmpty(text)) return min;
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 0) return min;
        var parsed = long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : long.MaxValue;
        return (int)Math.Clamp(parsed, min, max);
    }
}
