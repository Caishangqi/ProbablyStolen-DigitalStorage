using System;

namespace ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

/// <summary>One rule slot of a fluid cell, by its stable slot id; the cell that owns it is known to the caller.</summary>
public readonly struct FluidSlotRef : IEquatable<FluidSlotRef>
{
    /// <summary>Creates a reference to a slot id.</summary>
    public FluidSlotRef(int slotId)
    {
        SlotId = slotId >= 0 ? slotId : throw new ArgumentOutOfRangeException(nameof(slotId), slotId, "Slot ids are not negative.");
    }

    /// <summary>Gets the slot id from the cell's partition config.</summary>
    public int SlotId { get; }

    /// <inheritdoc />
    public bool Equals(FluidSlotRef other) => SlotId == other.SlotId;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FluidSlotRef other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => SlotId;

    /// <inheritdoc />
    public override string ToString() => $"slot {SlotId}";

    /// <summary>Compares two references by slot id.</summary>
    public static bool operator ==(FluidSlotRef left, FluidSlotRef right) => left.Equals(right);

    /// <summary>Compares two references by slot id.</summary>
    public static bool operator !=(FluidSlotRef left, FluidSlotRef right) => !left.Equals(right);
}
