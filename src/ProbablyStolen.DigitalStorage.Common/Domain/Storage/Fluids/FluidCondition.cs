using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// One condition of a fluid rule slot: a liquid's share of the incoming batch compared with a threshold in parts per
/// million. A liquid the batch lacks has a share of zero.
/// </summary>
public sealed class FluidCondition : IEquatable<FluidCondition>
{
    /// <summary>Parts per million in a whole batch.</summary>
    public const int Million = 1_000_000;

    /// <summary>The operators a fluid condition supports, in the order the editor offers them.</summary>
    public static readonly IReadOnlyList<PartitionOperator> Operators = Array.AsReadOnly(new[]
    {
        PartitionOperator.Contains, PartitionOperator.NotContains, PartitionOperator.Gt, PartitionOperator.Ge,
        PartitionOperator.Lt, PartitionOperator.Le, PartitionOperator.Range,
    });

    /// <summary>Creates a condition.</summary>
    /// <param name="key">The liquid tested.</param>
    /// <param name="op">One of <see cref="Operators"/>.</param>
    /// <param name="partsPerMillion">The threshold, or the lower bound of a range; zero for presence tests.</param>
    /// <param name="upperPartsPerMillion">The upper bound of a range; zero otherwise.</param>
    /// <exception cref="ArgumentOutOfRangeException">The operator is not supported or a bound does not fit it.</exception>
    public FluidCondition(FluidKey key, PartitionOperator op, int partsPerMillion = 0, int upperPartsPerMillion = 0)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        if (!Operators.Contains(op)) throw new ArgumentOutOfRangeException(nameof(op), op, "Fluid conditions do not support this operator.");
        if (!HasThresholdFor(op) && partsPerMillion != 0)
            throw new ArgumentOutOfRangeException(nameof(partsPerMillion), partsPerMillion, "A presence test has no threshold.");
        if (op != PartitionOperator.Range && upperPartsPerMillion != 0)
            throw new ArgumentOutOfRangeException(nameof(upperPartsPerMillion), upperPartsPerMillion, "Only a range has an upper bound.");
        if (partsPerMillion is < 0 or > Million || upperPartsPerMillion is < 0 or > Million)
            throw new ArgumentOutOfRangeException(nameof(partsPerMillion), partsPerMillion, "A threshold is a share of one million.");
        Operator = op;
        PartsPerMillion = partsPerMillion;
        UpperPartsPerMillion = upperPartsPerMillion;
    }

    /// <summary>Gets the liquid tested.</summary>
    public FluidKey Key { get; }

    /// <summary>Gets the comparison.</summary>
    public PartitionOperator Operator { get; }

    /// <summary>Gets the threshold, or the lower bound of a range, in parts per million.</summary>
    public int PartsPerMillion { get; }

    /// <summary>Gets the upper bound of a range in parts per million; zero for other operators.</summary>
    public int UpperPartsPerMillion { get; }

    /// <summary>Gets whether the condition carries a threshold.</summary>
    public bool HasThreshold => HasThresholdFor(Operator);

    /// <summary>Gets whether <paramref name="op"/> compares a share with a threshold.</summary>
    public static bool HasThresholdFor(PartitionOperator op) =>
        op is not (PartitionOperator.Contains or PartitionOperator.NotContains);

    /// <summary>Gets whether <paramref name="batch"/> passes this condition, using integer arithmetic only.</summary>
    public bool IsMetBy(FluidMixture batch)
    {
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        var amount = batch.Get(Key);
        // amount / total against ppm / 1e6, cross-multiplied in whole numbers so no share rounds across a threshold.
        var share = checked(amount * Million);
        long Bound(int ppm) => checked(ppm * batch.Total);
        return Operator switch
        {
            PartitionOperator.Contains => amount > 0,
            PartitionOperator.NotContains => amount <= 0,
            PartitionOperator.Gt => share > Bound(PartsPerMillion),
            PartitionOperator.Ge => share >= Bound(PartsPerMillion),
            PartitionOperator.Lt => share < Bound(PartsPerMillion),
            PartitionOperator.Le => share <= Bound(PartsPerMillion),
            PartitionOperator.Range => share >= Bound(PartsPerMillion) && share <= Bound(UpperPartsPerMillion),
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
    public bool Equals(FluidCondition? other) => other != null && Key.Equals(other.Key) && Operator == other.Operator &&
        PartsPerMillion == other.PartsPerMillion && UpperPartsPerMillion == other.UpperPartsPerMillion;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FluidCondition);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Operator, PartsPerMillion, UpperPartsPerMillion);
}
