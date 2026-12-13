using System;
using System.Globalization;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// The terminal identity of one bucket: the cell's session token and its rule slot. Buckets of the same liquid stay
/// separate entries. It names an entry only for this session and is never saved.
/// </summary>
public sealed class FluidBucketKey : Key, IEquatable<FluidBucketKey>
{
    /// <summary>Creates a key.</summary>
    public FluidBucketKey(int cellToken, int slotId)
    {
        CellToken = cellToken;
        SlotId = slotId >= 0 ? slotId : throw new ArgumentOutOfRangeException(nameof(slotId), slotId, "Slot ids are not negative.");
    }

    /// <summary>Gets the token the platform gave the cell for this session.</summary>
    public int CellToken { get; }

    /// <summary>Gets the rule slot id.</summary>
    public int SlotId { get; }

    /// <summary>Gets the bucket this key names.</summary>
    public FluidBucketTarget ToTarget() => new(CellToken, new FluidSlotRef(SlotId));

    /// <inheritdoc />
    public override KeyType GetKeyType() => KeyType.Fluids();

    /// <inheritdoc />
    public override string GetPrimaryKey() => GetId();

    /// <inheritdoc />
    public override string GetId() =>
        "fluid_bucket:" + CellToken.ToString(CultureInfo.InvariantCulture) + ":" + SlotId.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public bool Equals(FluidBucketKey? other) => other is not null && CellToken == other.CellToken && SlotId == other.SlotId;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FluidBucketKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => unchecked(CellToken * 397 ^ SlotId);

    /// <inheritdoc />
    public override string ToString() => GetId();
}
