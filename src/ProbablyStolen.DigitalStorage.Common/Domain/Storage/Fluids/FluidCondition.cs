using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>One condition of a fluid rule slot. Shares are parts per million of the incoming batch.</summary>
public sealed class FluidCondition : IEquatable<FluidCondition>
{
    /// <summary>Parts per million in a whole batch.</summary>
    public const int Million = 1_000_000;

    /// <summary>Creates a condition.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A threshold is outside 0 to one million, or given for Contains.</exception>
    public FluidCondition(FluidKey key, FluidConditionKind kind, int partsPerMillion = 0)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        if (kind == FluidConditionKind.Contains && partsPerMillion != 0)
            throw new ArgumentOutOfRangeException(nameof(partsPerMillion), partsPerMillion, "A presence condition has no threshold.");
        if (partsPerMillion < 0 || partsPerMillion > Million)
            throw new ArgumentOutOfRangeException(nameof(partsPerMillion), partsPerMillion, "A threshold is a share of one million.");
        Kind = kind;
        PartsPerMillion = partsPerMillion;
    }

    /// <summary>Gets the liquid tested.</summary>
    public FluidKey Key { get; }

    /// <summary>Gets the test.</summary>
    public FluidConditionKind Kind { get; }

    /// <summary>Gets the threshold in parts per million; zero for <see cref="FluidConditionKind.Contains"/>.</summary>
    public int PartsPerMillion { get; }

    /// <summary>Gets whether <paramref name="batch"/> passes this condition, using integer arithmetic only.</summary>
    public bool IsMetBy(FluidMixture batch)
    {
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        var amount = batch.Get(Key);
        if (amount <= 0) return false;
        // amount / total against ppm / 1e6, cross-multiplied in whole numbers so no share rounds across a threshold.
        var left = checked(amount * Million);
        var right = checked(PartsPerMillion * batch.Total);
        return Kind switch
        {
            FluidConditionKind.Contains => true,
            FluidConditionKind.Above => left > right,
            FluidConditionKind.Below => left < right,
            _ => false,
        };
    }

    /// <summary>Gets the share of <paramref name="part"/> in <paramref name="whole"/>, in parts per million.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The whole is not positive or the part is outside it.</exception>
    public static int PartsPerMillionOf(long part, long whole)
    {
        if (whole <= 0) throw new ArgumentOutOfRangeException(nameof(whole), whole, "The whole must hold liquid.");
        if (part < 0 || part > whole) throw new ArgumentOutOfRangeException(nameof(part), part, "A part must lie within its batch.");
        return (int)((checked(part * Million) * 2 + whole) / (2 * whole));
    }

    /// <inheritdoc />
    public bool Equals(FluidCondition? other) => other != null && Key.Equals(other.Key) && Kind == other.Kind &&
        PartsPerMillion == other.PartsPerMillion;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FluidCondition);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Kind, PartsPerMillion);
}
