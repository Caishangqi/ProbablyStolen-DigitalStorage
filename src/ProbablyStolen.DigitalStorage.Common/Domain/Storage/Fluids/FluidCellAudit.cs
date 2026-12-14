using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>Why a fluid cell failed its check; the cell is then kept as it is and not used.</summary>
public enum FluidAuditFailure
{
    /// <summary>The fluid format tag is missing or from another version.</summary>
    UnknownSchema = 1,

    /// <summary>The partition tag cannot be read.</summary>
    PartitionUnreadable = 2,

    /// <summary>The bucket bindings tag cannot be read.</summary>
    BindingsUnreadable = 3,

    /// <summary>A page other than the anchor is not a bucket page, or the anchor holds something.</summary>
    UnexpectedPage = 4,

    /// <summary>A bucket page does not hold exactly one bucket.</summary>
    BucketMissing = 5,

    /// <summary>A binding names a page that is not a bucket page, or a bucket page has no binding.</summary>
    BindingMismatch = 6,

    /// <summary>A bound slot is not in the partition.</summary>
    UnknownSlot = 7,

    /// <summary>The spare bucket holds liquid.</summary>
    SpareNotEmpty = 8,

    /// <summary>A bucket holds a liquid this game does not define.</summary>
    UnknownLiquid = 9,

    /// <summary>A bucket's capacity is invalid or below what it holds.</summary>
    InvalidCapacity = 10
}

/// <summary>What one native page of a fluid cell holds, read without changing it.</summary>
public sealed class FluidPageFacts
{
    /// <summary>Creates the facts of one page.</summary>
    public FluidPageFacts(PageKind kind, int roots, bool holdsBucket, bool unknownLiquid, long capacity, long volume)
    {
        Kind = kind;
        Roots = roots;
        HoldsBucket = holdsBucket;
        UnknownLiquid = unknownLiquid;
        Capacity = capacity;
        Volume = volume;
    }

    /// <summary>Gets the page kind recorded in the layout.</summary>
    public PageKind Kind { get; }

    /// <summary>Gets how many items the page holds.</summary>
    public int Roots { get; }

    /// <summary>Gets whether the page's only item is an internal bucket.</summary>
    public bool HoldsBucket { get; }

    /// <summary>Gets whether the bucket has a liquid amount the game does not define.</summary>
    public bool UnknownLiquid { get; }

    /// <summary>Gets the bucket's capacity in microlitres.</summary>
    public long Capacity { get; }

    /// <summary>Gets the bucket's volume in microlitres.</summary>
    public long Volume { get; }
}

/// <summary>
/// Checks a fluid cell after a load: its format, partition and bindings must read, every page past the anchor must be
/// a bucket page holding exactly one bucket, and the bindings must name each bucket page once. A cell that fails is
/// not repaired: what it holds stays where it is.
/// </summary>
public static class FluidCellAudit
{
    /// <summary>Gets the first failure, or null when the cell checks out.</summary>
    public static FluidAuditFailure? Check(int? schema, FluidPartitionConfig? partition, FluidBucketBinding? binding,
        IReadOnlyList<FluidPageFacts> pages)
    {
        if (pages == null) throw new ArgumentNullException(nameof(pages));
        if (schema is not { } version || !FluidCellSchema.IsReadable(version)) return FluidAuditFailure.UnknownSchema;
        if (partition == null) return FluidAuditFailure.PartitionUnreadable;
        if (binding == null) return FluidAuditFailure.BindingsUnreadable;
        if (pages.Count == 0 || pages[0].Kind != PageKind.Anchor || pages[0].Roots != 0) return FluidAuditFailure.UnexpectedPage;
        for (var index = 1; index < pages.Count; index++)
        {
            if (pages[index].Kind != PageKind.Bucket) return FluidAuditFailure.UnexpectedPage;
            if (pages[index].Roots != 1 || !pages[index].HoldsBucket) return FluidAuditFailure.BucketMissing;
        }

        var bound = new HashSet<int>(binding.AllPages);
        if (bound.Count != pages.Count - 1 || bound.Any(page => page < 1 || page >= pages.Count))
            return FluidAuditFailure.BindingMismatch;
        var configured = new HashSet<int>(partition.Slots.Select(slot => slot.SlotId));
        if (binding.SlotPages.Keys.Any(slot => !configured.Contains(slot))) return FluidAuditFailure.UnknownSlot;
        if (binding.SparePage is { } spare && pages[spare].Volume != 0) return FluidAuditFailure.SpareNotEmpty;
        for (var index = 1; index < pages.Count; index++)
        {
            if (pages[index].UnknownLiquid) return FluidAuditFailure.UnknownLiquid;
            if (!FluidBucketCapacity.IsValid(pages[index].Capacity) || pages[index].Volume > pages[index].Capacity)
                return FluidAuditFailure.InvalidCapacity;
        }

        return null;
    }
}
