using System;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>One liquid of the game, named by its stable liquid identifier. Amounts are in microlitres.</summary>
public sealed class FluidKey : Key, IEquatable<FluidKey>, IComparable<FluidKey>
{
    private FluidKey(string liquidId) => LiquidId = liquidId;

    /// <summary>Gets the stable liquid identifier, such as <c>water</c>.</summary>
    public string LiquidId { get; }

    /// <summary>Gets the key of a liquid.</summary>
    /// <exception cref="ArgumentException">The identifier is empty.</exception>
    public static FluidKey Of(string liquidId)
    {
        if (string.IsNullOrWhiteSpace(liquidId)) throw new ArgumentException("A liquid identifier is required.", nameof(liquidId));
        return new FluidKey(liquidId);
    }

    /// <summary>Gets whether <paramref name="key"/> is a liquid key.</summary>
    public static bool Is(Key? key) => key is FluidKey;

    /// <inheritdoc />
    public override KeyType GetKeyType() => FluidKeys.Instance;

    /// <inheritdoc />
    public override string GetPrimaryKey() => LiquidId;

    /// <inheritdoc />
    public override string GetId() => LiquidId;

    /// <inheritdoc />
    public bool Equals(FluidKey? other) => other is not null && string.Equals(LiquidId, other.LiquidId, StringComparison.Ordinal);

    /// <summary>Orders liquids by ordinal identifier.</summary>
    public int CompareTo(FluidKey? other) => other is null ? 1 : StringComparer.Ordinal.Compare(LiquidId, other.LiquidId);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FluidKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(LiquidId);

    /// <inheritdoc />
    public override string ToString() => LiquidId;

    /// <summary>Compares two liquid keys.</summary>
    public static bool operator ==(FluidKey? left, FluidKey? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Compares two liquid keys.</summary>
    public static bool operator !=(FluidKey? left, FluidKey? right) => !(left == right);
}
