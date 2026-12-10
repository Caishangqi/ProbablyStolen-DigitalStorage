using System;

namespace ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

/// <summary>Immutable visual settings for one tooltip panel.</summary>
public sealed class UiTooltipStyle
{
    private UiTooltipStyle(bool isNative, int? borderRgb, int? backgroundRgb, int? textRgb)
    {
        Validate(borderRgb, nameof(borderRgb));
        Validate(backgroundRgb, nameof(backgroundRgb));
        Validate(textRgb, nameof(textRgb));
        IsNative = isNative;
        BorderRgb = borderRgb;
        BackgroundRgb = backgroundRgb;
        TextRgb = textRgb;
    }

    /// <summary>Gets the native game frame and text presentation.</summary>
    public static UiTooltipStyle Native { get; } = new(true, null, null, null);

    /// <summary>Creates an RGB frame style. Colors use <c>0xRRGGBB</c>. Omitted colors keep the native color.</summary>
    public static UiTooltipStyle Rgb(int? borderRgb = null, int? backgroundRgb = null, int? textRgb = null) =>
        new(false, borderRgb, backgroundRgb, textRgb);

    /// <summary>Gets whether the native frame is used.</summary>
    public bool IsNative { get; }

    /// <summary>Gets the optional border color.</summary>
    public int? BorderRgb { get; }

    /// <summary>Gets the optional background color.</summary>
    public int? BackgroundRgb { get; }

    /// <summary>Gets the optional default plain text color.</summary>
    public int? TextRgb { get; }

    private static void Validate(int? value, string name)
    {
        if (value is < 0 or > 0xFFFFFF)
            throw new ArgumentOutOfRangeException(name, "RGB colors must be between 0x000000 and 0xFFFFFF.");
    }
}
