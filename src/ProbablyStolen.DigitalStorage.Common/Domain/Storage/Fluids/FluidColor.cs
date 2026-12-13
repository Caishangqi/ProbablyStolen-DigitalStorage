using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>One liquid's share in a color mix.</summary>
public readonly struct FluidColorPart
{
    /// <summary>Creates a part.</summary>
    /// <param name="amount">Microlitres held.</param>
    /// <param name="rgb">The liquid's 24-bit RGB color, or null when it has no valid color.</param>
    /// <param name="multiplier">The liquid's color strength; values below 1 count as 1.</param>
    public FluidColorPart(long amount, int? rgb, int multiplier)
    {
        Amount = amount;
        Rgb = rgb;
        Multiplier = multiplier;
    }

    /// <summary>Gets the microlitres held.</summary>
    public long Amount { get; }

    /// <summary>Gets the 24-bit RGB color, or null.</summary>
    public int? Rgb { get; }

    /// <summary>Gets the color strength.</summary>
    public int Multiplier { get; }
}

/// <summary>
/// Colors a fluid slot the way the game colors a transparent container: each liquid with a valid color counts by
/// microlitres times its color strength. Liquids without a valid color are skipped; when none has one the slot shows a
/// neutral grey-blue, so a real black liquid still shows black.
/// </summary>
public static class FluidColor
{
    /// <summary>The color shown when no liquid contributes a valid color.</summary>
    public const int NeutralRgb = 0x7A8C9E;

    /// <summary>Gets the mixed 24-bit RGB color, or <see cref="NeutralRgb"/> when nothing contributes.</summary>
    public static int Mix(IEnumerable<FluidColorPart> parts)
    {
        if (parts == null) throw new ArgumentNullException(nameof(parts));
        double weight = 0, red = 0, green = 0, blue = 0;
        foreach (var part in parts)
        {
            if (part.Amount <= 0 || part.Rgb is not { } rgb) continue;
            var share = (double)part.Amount * Math.Max(1, part.Multiplier);
            red += ((rgb >> 16) & 0xFF) * share;
            green += ((rgb >> 8) & 0xFF) * share;
            blue += (rgb & 0xFF) * share;
            weight += share;
        }

        if (weight <= 0) return NeutralRgb;
        return (Channel(red / weight) << 16) | (Channel(green / weight) << 8) | Channel(blue / weight);
    }

    /// <summary>Gets a slot's display color: its custom color, or the mix of what it holds.</summary>
    public static int Resolve(FluidRuleSlot? slot, IEnumerable<FluidColorPart> parts) =>
        slot is { ColorMode: FluidColorMode.Custom, CustomRgb: { } custom } ? custom : Mix(parts);

    private static int Channel(double value) => Math.Max(0, Math.Min(255, (int)Math.Round(value, MidpointRounding.AwayFromZero)));
}
