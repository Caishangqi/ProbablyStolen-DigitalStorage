using System;

namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>A unit energy amounts can be given in.</summary>
/// <remarks>
/// The network counts in the game's own kJ. No other unit has a conversion the game defines, so converting between
/// different units is refused instead of assuming a ratio.
/// </remarks>
public sealed class PowerUnit
{
    private PowerUnit(string symbolName, string unlocalizedName)
    {
        SymbolName = symbolName;
        UnlocalizedName = unlocalizedName;
    }

    /// <summary>Gets the game's energy unit, kJ; one network unit equals one kJ.</summary>
    public static PowerUnit Native { get; } = new("kJ", "digital_storage.power_unit.native");

    /// <summary>Gets the short symbol shown after amounts.</summary>
    public string SymbolName { get; }

    /// <summary>Gets the localization key of the unit name.</summary>
    public string UnlocalizedName { get; }

    /// <summary>Gets the short symbol shown after amounts.</summary>
    public string GetSymbolName() => SymbolName;

    /// <summary>Converts an amount in this unit into <paramref name="target"/>.</summary>
    /// <exception cref="NotSupportedException">The units differ and the game defines no conversion between them.</exception>
    public double ConvertTo(PowerUnit target, double amount)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        return ReferenceEquals(target, this) ? amount
            : throw new NotSupportedException($"No conversion from {SymbolName} to {target.SymbolName}.");
    }
}
