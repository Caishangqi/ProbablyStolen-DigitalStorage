using System;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>
/// Writes a non-negative number in at most a given number of characters, for slot corners. A number that is too long
/// is divided by 1000 until it fits, with a K, M, G, T, P or E suffix and one decimal when that still fits. Digits are
/// cut, never rounded up, so a label never shows more than is stored.
/// </summary>
public static class ReadableNumberConverter
{
    private const int DivisionBase = 1000;
    private const string Suffixes = "KMGTPE";
    private const decimal Negligible = 0.000000001m;

    /// <summary>Writes a whole number within <paramref name="width"/> characters.</summary>
    public static string Format(long number, int width)
    {
        if (number < 0) throw new ArgumentOutOfRangeException(nameof(number), number, "A negative number cannot be formatted.");
        if (width < 3) throw new ArgumentOutOfRangeException(nameof(width), width, "A width of at least three is required.");
        return WholeWithin(number, width);
    }

    /// <summary>
    /// Writes a number with a fraction within <paramref name="width"/> characters. A fraction too small for the space
    /// left is dropped and the result starts with <c>~</c>.
    /// </summary>
    public static string Format(decimal number, int width)
    {
        if (number < 0) throw new ArgumentOutOfRangeException(nameof(number), number, "A negative number cannot be formatted.");
        if (width < 3) throw new ArgumentOutOfRangeException(nameof(width), width, "A width of at least three is required.");
        var whole = decimal.Truncate(number);
        var integerDigits = whole == 0 ? 0 : Whole((long)whole).Length;
        var fractionalDigits = width - integerDigits - 1;
        var fraction = number - whole;
        if (fraction < Negligible || integerDigits > width - 1) return WholeWithin((long)whole, width);
        if (fraction + Negligible < Pow10(-fractionalDigits)) return "~" + WholeWithin((long)whole, width - 1);

        var scale = Pow10(fractionalDigits);
        var cut = decimal.Truncate(number * scale) / scale;
        var written = cut.ToString("0.############################", CultureInfo.InvariantCulture);
        return whole == 0 ? written.Substring(1) : written;
    }

    private static string WholeWithin(long number, int width)
    {
        var text = Whole(number);
        if (text.Length <= width) return text;

        var reduced = number;
        var previous = number;
        var exponent = -1;
        var size = text.Length;
        while (size > width)
        {
            previous = reduced;
            reduced /= DivisionBase;
            exponent++;
            size = Whole(reduced).Length + 1;
        }

        var suffix = Suffixes[exponent];
        var tenth = previous % DivisionBase / 100;
        var withPrecision = Whole(previous / DivisionBase) + (tenth == 0 ? string.Empty : "." + Whole(tenth)) + suffix;
        return withPrecision.Length <= width ? withPrecision : Whole(reduced) + suffix;
    }

    private static string Whole(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static decimal Pow10(int exponent)
    {
        var result = 1m;
        for (var index = 0; index < Math.Abs(exponent); index++) result *= 10;
        return exponent < 0 ? 1 / result : result;
    }
}
