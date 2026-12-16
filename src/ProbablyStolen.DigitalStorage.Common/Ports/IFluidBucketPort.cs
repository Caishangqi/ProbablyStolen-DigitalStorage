using System.Collections.Generic;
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

/// <summary>
/// The internal buckets of one fluid cell; Platform keeps them on locked pages of the cell. A slot's buckets are kept in
/// order: new buckets join at the end and only the last one is released.
/// </summary>
public interface IFluidBucketPort
{
    /// <summary>Opens a slot's buckets against current bindings. A verified unbound slot returns true with none.</summary>
    bool TryOpen(FluidSlotRef slot, out IReadOnlyList<IFluidEndpoint> buckets);

    /// <summary>Takes one binding snapshot for a synchronous read pass. Its endpoints must not be used for writes.</summary>
    bool TryOpenSnapshot(out IReadOnlyDictionary<int, IReadOnlyList<IFluidEndpoint>> buckets);

    /// <summary>Adds the cell's empty spare bucket as the slot's last bucket.</summary>
    FluidPortOutcome BindSpare(FluidSlotRef slot);

    /// <summary>Creates a new empty bucket page and adds it as the slot's last bucket.</summary>
    FluidPortOutcome AllocateBucket(FluidSlotRef slot);

    /// <summary>Grows one of the slot's buckets to at least the given capacity; on failure the old bucket stays.</summary>
    FluidPortOutcome EnsureCapacity(FluidSlotRef slot, int bucket, long capacityMicroliters);

    /// <summary>Unbinds the slot's last bucket once it reads back empty, keeping it as the spare or removing its page.</summary>
    FluidPortOutcome ReleaseBucket(FluidSlotRef slot);
}
