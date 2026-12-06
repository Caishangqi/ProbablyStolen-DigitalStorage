using System;

namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>Scales an energy amount between a caller's request and the network's balance.</summary>
public sealed class PowerMultiplier
{
    private PowerMultiplier(double multiplier)
    {
        Multiplier = multiplier;
    }

    /// <summary>Gets the multiplier that leaves amounts unchanged.</summary>
    public static PowerMultiplier One { get; } = new(1.0);

    /// <summary>Gets the multiplier taken from the mod configuration; it is 1 until a setting changes it.</summary>
    public static PowerMultiplier Config { get; } = new(1.0);

    /// <summary>Gets the factor applied to amounts.</summary>
    public double Multiplier { get; }

    /// <summary>Converts a requested amount into the network amount.</summary>
    public double Multiply(double amount) => amount * Multiplier;

    /// <summary>Converts a network amount back into the requested amount.</summary>
    public double Divide(double amount) => amount / Multiplier;

    /// <summary>Creates a multiplier with a fixed positive factor.</summary>
    public static PowerMultiplier Of(double multiplier) =>
        multiplier > 0 && !double.IsInfinity(multiplier) ? new PowerMultiplier(multiplier)
            : throw new ArgumentOutOfRangeException(nameof(multiplier));
}
