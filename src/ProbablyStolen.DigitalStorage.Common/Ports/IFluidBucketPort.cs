using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>What happened to a bucket page operation.</summary>
public enum FluidPortOutcome
{
    /// <summary>The operation was done and verified.</summary>
    Done = 0,

    /// <summary>The cell has no spare bucket to bind.</summary>
    NoSpare = 1,

    /// <summary>The native side refused; nothing changed.</summary>
    Refused = 2,

    /// <summary>The operation could not be verified; the cell must be protected.</summary>
    Uncertain = 3
}

/// <summary>The internal buckets of one fluid cell; Platform keeps them on locked pages of the cell.</summary>
public interface IFluidBucketPort
{
    /// <summary>Opens the bucket bound to a slot; null when the slot has none.</summary>
    IFluidEndpoint? Open(FluidSlotRef slot);

    /// <summary>Binds the cell's empty spare bucket to a slot.</summary>
    FluidPortOutcome BindSpare(FluidSlotRef slot);

    /// <summary>Creates a new empty bucket page and binds it to a slot.</summary>
    FluidPortOutcome AllocateBucket(FluidSlotRef slot);

    /// <summary>Grows the slot's bucket to at least the given capacity; on failure the old bucket stays.</summary>
    FluidPortOutcome EnsureCapacity(FluidSlotRef slot, long capacityMicroliters);

    /// <summary>Unbinds a bucket that read back empty, keeping it as the spare or removing its page.</summary>
    FluidPortOutcome ReleaseBucket(FluidSlotRef slot);
}
