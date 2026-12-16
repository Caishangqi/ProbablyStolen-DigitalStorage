using System;

namespace ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

/// <summary>
/// A short label drawn as a colored chip in a row above a tooltip, such as a category name. Colors use
/// <c>0xRRGGBB</c>.
/// </summary>
public sealed class UiTooltipBadge : IEquatable<UiTooltipBadge>
{
    /// <summary>Creates a badge.</summary>
    /// <param name="text">The plain label; rich text tags are shown as written.</param>
    /// <param name="backgroundRgb">The chip fill.</param>
    /// <param name="borderRgb">The chip frame.</param>
    /// <param name="textRgb">The label color.</param>
    public UiTooltipBadge(string text, int backgroundRgb, int borderRgb, int textRgb = 0xFFFFFF)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("A badge needs a label.", nameof(text));
        Text = text;
        BackgroundRgb = Validate(backgroundRgb, nameof(backgroundRgb));
        BorderRgb = Validate(borderRgb, nameof(borderRgb));
        TextRgb = Validate(textRgb, nameof(textRgb));
    }

    /// <summary>Gets the label.</summary>
    public string Text { get; }

    /// <summary>Gets the chip fill.</summary>
    public int BackgroundRgb { get; }

    /// <summary>Gets the chip frame.</summary>
    public int BorderRgb { get; }

    /// <summary>Gets the label color.</summary>
    public int TextRgb { get; }

    /// <inheritdoc />
    public bool Equals(UiTooltipBadge? other) => other != null && string.Equals(Text, other.Text, StringComparison.Ordinal) &&
        BackgroundRgb == other.BackgroundRgb && BorderRgb == other.BorderRgb && TextRgb == other.TextRgb;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as UiTooltipBadge);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            var hash = StringComparer.Ordinal.GetHashCode(Text);
            hash = hash * 31 + BackgroundRgb;
            hash = hash * 31 + BorderRgb;
            return hash * 31 + TextRgb;
        }
    }

    private static int Validate(int value, string name) => value is < 0 or > 0xFFFFFF
        ? throw new ArgumentOutOfRangeException(name, "RGB colors must be between 0x000000 and 0xFFFFFF.")
        : value;
}
