using System;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Client.Ui;

internal sealed class DragAmountBadgeStyle
{
    internal const int DefaultOffsetX = 16;
    internal const int DefaultOffsetY = 4;
    internal const int DefaultSizePercent = 155;
    internal const int DefaultPulsePercent = 25;
    internal const string DefaultTextColor = "#FFFFFFFF";
    internal const string DefaultBackgroundColor = "#00000099";

    internal DragAmountBadgeStyle(int offsetX, int offsetY, int sizePercent, int pulsePercent,
        string? textColor, string? backgroundColor)
    {
        OffsetX = Math.Clamp(offsetX, 8, 64);
        OffsetY = Math.Clamp(offsetY, -32, 48);
        FontScale = Math.Clamp(sizePercent, 75, 250) / 100f;
        PeakScale = 1f + Math.Clamp(pulsePercent, 0, 75) / 100f;
        TextRgba = ReadRgba(textColor, 0xFFFFFFFF);
        BackgroundRgba = ReadRgba(backgroundColor, 0x00000099);
    }

    internal int OffsetX { get; }
    internal int OffsetY { get; }
    internal float FontScale { get; }
    internal float PeakScale { get; }
    internal uint TextRgba { get; }
    internal uint BackgroundRgba { get; }

    private static uint ReadRgba(string? value, uint fallback)
    {
        var hex = value.AsSpan().Trim();
        if (hex.Length is not (7 or 9) || hex[0] != '#' ||
            !uint.TryParse(hex[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgba))
            return fallback;

        return hex.Length == 7 ? (rgba << 8) | 0xFFu : rgba;
    }
}
