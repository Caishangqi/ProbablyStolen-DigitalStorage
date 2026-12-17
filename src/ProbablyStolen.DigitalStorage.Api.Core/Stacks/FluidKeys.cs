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
    /// Formats microlitres. The unit follows the volume: µL below 1 mL, mL below 1 L, otherwise L.
    /// <see cref="AmountFormat.Full"/> keeps every digit and appends the unit. A slot label is the number alone, in at
    /// most four characters (three in a large font), cut rather than rounded; <see cref="GetUnitSymbol(long)"/> gives
    /// its unit.
    /// </summary>
    public override string FormatAmount(long amount, AmountFormat format)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount cannot be negative.");
        var unit = UnitOf(amount);
        return format switch
        {
            AmountFormat.Slot => ReadableNumberConverter.Format((decimal)amount / unit, 4),
            AmountFormat.SlotLargeFont => ReadableNumberConverter.Format((decimal)amount / unit, 3),
            _ => (unit == 1 ? Whole(amount) : Decimal(amount, unit == Millilitre ? 3 : 6)) + " " + SymbolOf(unit),
        };
    }

    /// <inheritdoc />
    public override string GetUnitSymbol(long amount)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount cannot be negative.");
        return SymbolOf(UnitOf(amount));
    }

    private static long UnitOf(long amount) => amount < Millilitre ? 1 : amount < Litre ? Millilitre : Litre;

    private static string SymbolOf(long unit) => unit == 1 ? "µL" : unit == Millilitre ? "mL" : "L";

    private static string Whole(long value) => value.ToString(CultureInfo.InvariantCulture);

    // Writes amount / 10^scale with every decimal and no trailing zeros.
    private static string Decimal(long amount, int scale)
    {
        long unit = 1;
        for (var index = 0; index < scale; index++) unit *= 10;
        var fraction = Whole(amount % unit).PadLeft(scale, '0').TrimEnd('0');
        var whole = Whole(amount / unit);
        return fraction.Length == 0 ? whole : whole + "." + fraction;
    }
}
