using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>The unit a volume limit of a fluid rule is shown and entered in. Limits are always stored in microlitres.</summary>
public enum FluidVolumeUnit
{
    /// <summary>Millilitres.</summary>
    Millilitre,

    /// <summary>Litres.</summary>
    Litre,

    /// <summary>Microlitres.</summary>
    Microlitre,
}

/// <summary>Converts volume limits between microlitres and the text of one unit, without rounding.</summary>
public static class FluidVolumeText
{
    /// <summary>The units a player can choose, largest first.</summary>
    public static readonly IReadOnlyList<FluidVolumeUnit> Units = Array.AsReadOnly(new[]
    {
        FluidVolumeUnit.Litre, FluidVolumeUnit.Millilitre, FluidVolumeUnit.Microlitre,
    });

    /// <summary>Gets the unit's symbol.</summary>
    public static string Symbol(FluidVolumeUnit unit) => unit switch
    {
        FluidVolumeUnit.Millilitre => "mL",
        FluidVolumeUnit.Litre => "L",
        FluidVolumeUnit.Microlitre => "µL",
        _ => throw new ArgumentOutOfRangeException(nameof(unit)),
    };

    /// <summary>Formats a volume as an exact number of the unit, without trailing zeros.</summary>
    public static string Format(long microlitres, FluidVolumeUnit unit) =>
        ((decimal)microlitres / Size(unit)).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>
    /// Parses player input as a number of the unit. A decimal comma is accepted, but "1,000" is refused because it may
    /// mean a thousand. Returns false for anything that is not a whole number of microlitres in range.
    /// </summary>
    public static bool TryParse(string? text, FluidVolumeUnit unit, out QuantityLimit limit)
    {
        limit = QuantityLimit.Unset;
        if (text == null || MayGroupThousands(text.Trim()) || !decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var value) || value > QuantityLimit.MaxVolume) return false;
        var microlitres = value * Size(unit);
        if (microlitres > QuantityLimit.MaxVolume || microlitres != decimal.Truncate(microlitres)) return false;
        limit = QuantityLimit.OfVolume((long)microlitres);
        return true;
    }

    private static bool MayGroupThousands(string text)
    {
        var comma = text.IndexOf(',');
        return comma > 0 && text.Length - comma == 4 && text.Substring(0, comma).Trim('0').Length != 0;
    }

    private static int Size(FluidVolumeUnit unit) => unit switch
    {
        FluidVolumeUnit.Millilitre => 1_000,
        FluidVolumeUnit.Litre => 1_000_000,
        FluidVolumeUnit.Microlitre => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(unit)),
    };
}
