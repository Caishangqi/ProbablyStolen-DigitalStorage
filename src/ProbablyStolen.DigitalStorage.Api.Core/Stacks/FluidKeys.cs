using System;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>
/// The fluid key type. The base unit is the microlitre, the game's own liquid unit; a storage byte holds 100 mL.
/// </summary>
public sealed class FluidKeys : KeyType
{
    /// <summary>Microlitres in one millilitre.</summary>
    public const long Millilitre = 1_000;

    /// <summary>Microlitres in one litre.</summary>
    public const long Litre = 1_000_000;

    /// <summary>Gets the fluid type.</summary>
    public static readonly FluidKeys Instance = new();

    private FluidKeys() : base("fluids", typeof(FluidKey), "key_type_fluids")
    {
    }

    /// <inheritdoc />
    public override int GetAmountPerOperation() => (int)Millilitre;

    /// <inheritdoc />
    public override int GetAmountPerByte() => 100_000;

    /// <inheritdoc />
    public override int GetAmountPerUnit() => (int)Litre;

    /// <inheritdoc />
    public override string GetUnitSymbol() => "L";

    /// <summary>
    /// Formats microlitres. Below 1 mL the amount is whole µL; below 1 L it is whole mL, rounded down; from 1 L it is
    /// litres with at most two decimals, rounded down and without trailing zeros. <see cref="AmountFormat.Full"/>
    /// keeps every digit in the same unit.
    /// </summary>
    public override string FormatAmount(long amount, AmountFormat format)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount cannot be negative.");
        var full = format == AmountFormat.Full;
        if (amount < Millilitre) return Whole(amount) + " µL";
        if (amount < Litre) return (full ? Decimal(amount, 3, 3) : Whole(amount / Millilitre)) + " mL";
        return Decimal(amount, 6, full ? 6 : 2) + " L";
    }

    private static string Whole(long value) => value.ToString(CultureInfo.InvariantCulture);

    // Writes amount / 10^scale with the first `digits` decimals, cut rather than rounded so a label never shows more
    // than is stored.
    private static string Decimal(long amount, int scale, int digits)
    {
        long unit = 1;
        for (var index = 0; index < scale; index++) unit *= 10;
        var fraction = Whole(amount % unit).PadLeft(scale, '0').Substring(0, digits).TrimEnd('0');
        var whole = Whole(amount / unit);
        return fraction.Length == 0 ? whole : whole + "." + fraction;
    }
}
