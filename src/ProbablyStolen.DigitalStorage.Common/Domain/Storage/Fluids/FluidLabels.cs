using System;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// The purity labels a native liquid container carries: the purity it claims, whether its real purity is exposed and
/// whether a test strip has checked it. They travel with the liquid when it is poured.
/// </summary>
public sealed class FluidLabels : IEquatable<FluidLabels>
{
    /// <summary>No labels: an empty container.</summary>
    public static readonly FluidLabels None = new(null, false, false);

    /// <summary>Creates labels.</summary>
    public FluidLabels(int? claimedPurity, bool exposed, bool stripTested)
    {
        ClaimedPurity = claimedPurity;
        Exposed = exposed;
        StripTested = stripTested;
    }

    /// <summary>Gets the purity the container claims, in the game's purity units, or null when it claims none.</summary>
    public int? ClaimedPurity { get; }

    /// <summary>Gets whether the real purity is shown instead of the claimed one.</summary>
    public bool Exposed { get; }

    /// <summary>Gets whether a test strip has checked the liquid since it last changed.</summary>
    public bool StripTested { get; }

    /// <inheritdoc />
    public bool Equals(FluidLabels? other) => other != null && ClaimedPurity == other.ClaimedPurity &&
        Exposed == other.Exposed && StripTested == other.StripTested;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FluidLabels);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(ClaimedPurity, Exposed, StripTested);
}
