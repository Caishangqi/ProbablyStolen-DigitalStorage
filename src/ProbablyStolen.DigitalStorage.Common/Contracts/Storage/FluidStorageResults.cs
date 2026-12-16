using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

/// <summary>Why a fluid transfer moved less than requested.</summary>
public enum FluidStoreReason
{
    /// <summary>The request was met.</summary>
    None = 0,

    /// <summary>No slot rule accepts the mixture.</summary>
    Mismatch = 1,

    /// <summary>The cell's bytes are used up.</summary>
    Capacity = 2,

    /// <summary>No empty slot is left, or its type cost does not fit.</summary>
    TypeLimit = 3,

    /// <summary>A bucket the slot needed could not be grown.</summary>
    BucketFull = 4,

    /// <summary>The cell only releases liquid.</summary>
    ReadOnly = 5,

    /// <summary>The slot holds no liquid.</summary>
    Empty = 6,

    /// <summary>The slot id is not in the cell's partition.</summary>
    UnknownSlot = 7,

    /// <summary>The native bucket refused the change; nothing moved.</summary>
    Refused = 8,

    /// <summary>The cell state could not be verified and must be protected.</summary>
    Uncertain = 9,

    /// <summary>The receiving container is full.</summary>
    TargetFull = 10,

    /// <summary>The destination slot reached its equal distribution quota.</summary>
    DistributionQuota = 11
}

/// <summary>The result of <see cref="IFluidStorage.Insert"/>.</summary>
public sealed class FluidInsertResult
{
    /// <summary>Creates a result.</summary>
    public FluidInsertResult(FluidMixture moved, FluidSlotRef? slot, FluidStoreReason reason,
        bool liquidWriteUncertain = false, bool cellChanged = false)
    {
        Moved = moved ?? throw new ArgumentNullException(nameof(moved));
        Slot = slot;
        Reason = reason;
        LiquidWriteUncertain = liquidWriteUncertain;
        CellChanged = cellChanged;
    }

    /// <summary>Gets the components that went in; the caller takes exactly these out of the source.</summary>
    public FluidMixture Moved { get; }

    /// <summary>Gets the microlitres that went in.</summary>
    public long Inserted => Moved.Total;

    /// <summary>Gets the slot that received liquid, or the slot that was tried when nothing moved.</summary>
    public FluidSlotRef? Slot { get; }

    /// <summary>Gets why less than requested moved; <see cref="FluidStoreReason.None"/> when the request was met.</summary>
    public FluidStoreReason Reason { get; }

    /// <summary>Gets whether unconfirmed liquid may have entered the cell. In that case the source must not be refunded.</summary>
    public bool LiquidWriteUncertain { get; }

    /// <summary>Gets whether a committed insertion changed the cell, including metadata-only changes.</summary>
    public bool CellChanged { get; }

    /// <summary>Creates a result with no confirmed liquid moved.</summary>
    public static FluidInsertResult Nothing(FluidSlotRef? slot, FluidStoreReason reason, bool liquidWriteUncertain = false,
        bool cellChanged = false) => new(FluidMixture.Empty, slot, reason, liquidWriteUncertain, cellChanged);
}

/// <summary>The result of <see cref="IFluidStorage.Extract"/>.</summary>
public sealed class FluidExtractResult
{
    /// <summary>Creates a result.</summary>
    public FluidExtractResult(FluidMixture moved, FluidStoreReason reason, bool liquidWriteUncertain = false,
        bool cellChanged = false)
    {
        Moved = moved ?? throw new ArgumentNullException(nameof(moved));
        Reason = reason;
        LiquidWriteUncertain = liquidWriteUncertain;
        CellChanged = cellChanged;
    }

    /// <summary>Gets the components that came out, with the bucket's temperature and labels.</summary>
    public FluidMixture Moved { get; }

    /// <summary>Gets the microlitres that came out.</summary>
    public long Extracted => Moved.Total;

    /// <summary>Gets why less than requested moved; <see cref="FluidStoreReason.None"/> when the request was met.</summary>
    public FluidStoreReason Reason { get; }

    /// <summary>Gets whether an unconfirmed write may have removed liquid from the bucket.</summary>
    public bool LiquidWriteUncertain { get; }

    /// <summary>
    /// Gets whether the cell changed although nothing came out: fewer buckets can need a larger one, and that bucket
    /// keeps its new capacity when the liquid write is then refused.
    /// </summary>
    public bool CellChanged { get; }

    /// <summary>Creates a result with no confirmed liquid moved.</summary>
    public static FluidExtractResult Nothing(FluidStoreReason reason, bool liquidWriteUncertain = false,
        bool cellChanged = false) => new(FluidMixture.Empty, reason, liquidWriteUncertain, cellChanged);
}

/// <summary>One slot that holds liquid, as read from its buckets.</summary>
public sealed class FluidBucketView
{
    /// <summary>Creates a view.</summary>
    public FluidBucketView(FluidRuleSlot rule, FluidMixture contents, long capacity, int buckets)
    {
        Rule = rule ?? throw new ArgumentNullException(nameof(rule));
        Contents = contents ?? throw new ArgumentNullException(nameof(contents));
        Capacity = capacity >= 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));
        Buckets = buckets >= 0 ? buckets : throw new ArgumentOutOfRangeException(nameof(buckets));
    }

    /// <summary>Gets the slot.</summary>
    public FluidSlotRef Slot => new(Rule.SlotId);

    /// <summary>Gets the slot rule, names and color.</summary>
    public FluidRuleSlot Rule { get; }

    /// <summary>Gets what the slot's buckets hold together.</summary>
    public FluidMixture Contents { get; }

    /// <summary>Gets the capacity of the slot's buckets together, in microlitres.</summary>
    public long Capacity { get; }

    /// <summary>Gets how many internal buckets hold the slot's liquid.</summary>
    public int Buckets { get; }
}
