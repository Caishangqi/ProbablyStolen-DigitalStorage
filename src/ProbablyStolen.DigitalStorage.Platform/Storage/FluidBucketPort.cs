using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// The internal buckets of one fluid cell. Each bucket is the only item on its own locked bucket page, and the
/// <see cref="FluidCellTags.BindingsTag"/> tag names the pages of each filled slot, in order, and of the one spare. A
/// step that cannot be confirmed reports <see cref="FluidPortOutcome.Uncertain"/>; the caller then protects the cell,
/// and nothing here rewrites unverified contents.
/// </summary>
internal sealed class FluidBucketPort : IFluidBucketPort
{
    private readonly GameItem _cell;
    private readonly Func<GameItem> _createBucket;
    private readonly CellDiagnostics _diagnostics;

    internal FluidBucketPort(GameItem cell, Func<GameItem> createBucket, CellDiagnostics diagnostics)
    {
        _cell = cell ?? throw new ArgumentNullException(nameof(cell));
        _createBucket = createBucket ?? throw new ArgumentNullException(nameof(createBucket));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
    }

    /// <inheritdoc />
    public bool TryOpen(FluidSlotRef slot, out IReadOnlyList<IFluidEndpoint> buckets)
    {
        buckets = Array.Empty<IFluidEndpoint>();
        return FluidCellTags.TryReadBindings(_cell, out var binding) && TryOpenPages(binding!.PagesOf(slot.SlotId), out buckets);
    }

    /// <inheritdoc />
    public bool TryOpenSnapshot(out IReadOnlyDictionary<int, IReadOnlyList<IFluidEndpoint>> buckets)
    {
        var snapshot = new Dictionary<int, IReadOnlyList<IFluidEndpoint>>();
        buckets = snapshot;
        if (!FluidCellTags.TryReadBindings(_cell, out var binding)) return false;
        foreach (var (slotId, pages) in binding!.SlotPages)
        {
            if (!TryOpenPages(pages, out var opened)) return false;
            snapshot.Add(slotId, opened);
        }
        return true;
    }

    private bool TryOpenPages(IReadOnlyList<int> pages, out IReadOnlyList<IFluidEndpoint> buckets)
    {
        var opened = new IFluidEndpoint[pages.Count];
        buckets = opened;
        for (var index = 0; index < pages.Count; index++)
        {
            if (BucketOn(_cell, pages[index]) is not { } bucket || NativeLiquid.HasUnknownLiquid(bucket)) return false;
            opened[index] = new FluidBucketEndpoint(bucket);
        }
        return true;
    }

    /// <inheritdoc />
    public FluidPortOutcome BindSpare(FluidSlotRef slot)
    {
        if (!FluidCellTags.TryReadBindings(_cell, out var binding)) return FluidPortOutcome.Uncertain;
        if (binding!.SparePage is not { } spare) return FluidPortOutcome.NoSpare;
        if (BucketOn(_cell, spare) is not { } bucket || !IsKnownEmpty(bucket)) return FluidPortOutcome.Uncertain;
        var next = binding.BindSpare(slot.SlotId);
        if (!next.TryFormat(out _)) return FluidPortOutcome.Refused;
        if (TryWriteSetupBindings(next)) return FluidPortOutcome.Done;
        return TryRestoreSetupBindings(binding, next) ? FluidPortOutcome.Refused : FluidPortOutcome.Uncertain;
    }

    /// <inheritdoc />
    public FluidPortOutcome AllocateBucket(FluidSlotRef slot)
    {
        if (!FluidCellTags.TryReadBindings(_cell, out var binding) || !CellTags.TryReadLayout(_cell, out var layout))
            return FluidPortOutcome.Uncertain;

        var pageIndex = layout!.Pages.Count;
        var next = binding!.Bind(slot.SlotId, pageIndex);
        if (!next.TryFormat(out _)) return FluidPortOutcome.Refused;

        GameItem bucket;
        try
        {
            bucket = _createBucket();
        }
        catch (Exception error)
        {
            Report("fluid_bucket_create_failed", "A new bucket could not be created.", error);
            return FluidPortOutcome.Refused;
        }

        GameGridInventory? page = null;
        PageGeometry? geometry = null;
        var bindingWriteStarted = false;
        try
        {
            var size = CellPages.SizeOf(bucket);
            if (StripLayout.Fits(size))
            {
                geometry = PageGeometry.Bucket(size);
                if (CellPages.TryAppendBucketPage(_cell, geometry.Value, created => page = created) &&
                    page != null && IsKnownEmpty(bucket) && Place(bucket, page) && BindingsMatch(binding))
                {
                    bindingWriteStarted = true;
                    if (TryWriteSetupBindings(next)) return FluidPortOutcome.Done;
                }
            }
        }
        catch (Exception error)
        {
            Report("fluid_bucket_setup_failed", "The new bucket could not be set up.", error);
        }

        try
        {
            // Verify the old binding before removing any material. An unverified record keeps its page and bucket.
            if ((!bindingWriteStarted || TryRestoreSetupBindings(binding, next)) && BindingsMatch(binding) &&
                !binding.AllPages.Contains(pageIndex) && RemoveNewBucket(bucket, page, layout, geometry, binding) &&
                CellTags.HasLayout(_cell, layout) && CellPages.IsComplete(_cell)) return FluidPortOutcome.Refused;
        }
        catch (Exception error)
        {
            Report("fluid_bucket_rollback_failed", "A new bucket page could not be removed again.", error);
            return FluidPortOutcome.Uncertain;
        }
        Report("fluid_bucket_rollback_failed", "A new bucket page could not be removed again.", null);
        return FluidPortOutcome.Uncertain;
    }

    private bool RemoveNewBucket(GameItem bucket, GameGridInventory? page, LayoutDescriptor before,
        PageGeometry? geometry, FluidBucketBinding binding)
    {
        if (!IsKnownEmpty(bucket)) return false;
        var index = before.Pages.Count;
        if (CellPages.Tabs(_cell)?.count == index && CellTags.HasLayout(_cell, before) && CellPages.IsComplete(_cell))
        {
            if (bucket.parentInventory != null) return false;
            bucket.Destroy();
            return true;
        }

        if (page == null || !geometry.HasValue || !CellPages.CanRemoveNewBucketPage(_cell, before, geometry.Value, page))
            return false;
        if (ReferenceEquals(bucket.parentInventory, page) && (page.childItems.Count != 1 ||
            !ReferenceEquals(page.childItems[0], bucket) || !page.Expel(bucket))) return false;
        if (bucket.parentInventory != null || page.childItems.Count != 0 || !BindingsMatch(binding)) return false;
        bucket.Destroy();
        return CellPages.TryRemoveNewBucketPage(_cell, before, geometry.Value, page);
    }

    private bool TryWriteSetupBindings(FluidBucketBinding binding)
    {
        try
        {
            return WriteBindingsChecked(binding);
        }
        catch (Exception error)
        {
            Report("fluid_bucket_binding_write_failed", "The bucket bindings could not be written.", error);
            return false;
        }
    }

    private bool TryRestoreSetupBindings(FluidBucketBinding before, FluidBucketBinding attempted)
    {
        try
        {
            if (FluidCellTags.TryReadBindings(_cell, out var current) && !before.Equals(current) && !attempted.Equals(current))
                return false;
        }
        catch (Exception error)
        {
            Report("fluid_bucket_binding_read_failed", "The bucket bindings could not be read before rollback.", error);
        }
        return TryWriteSetupBindings(before);
    }

    private bool BindingsMatch(FluidBucketBinding expected) =>
        FluidCellTags.TryReadBindings(_cell, out var actual) && expected.Equals(actual);

    private static bool IsKnownEmpty(GameItem bucket) =>
        !NativeLiquid.HasUnknownLiquid(bucket) && NativeLiquid.Read(bucket).IsEmpty;

    /// <inheritdoc />
    public FluidPortOutcome EnsureCapacity(FluidSlotRef slot, int bucketIndex, long capacityMicroliters)
    {
        if (capacityMicroliters <= 0 || capacityMicroliters > FluidBucketCapacity.SafeMaximum) return FluidPortOutcome.Refused;
        if (!FluidCellTags.TryReadBindings(_cell, out var binding)) return FluidPortOutcome.Uncertain;
        var pages = binding!.PagesOf(slot.SlotId);
        if (bucketIndex < 0 || bucketIndex >= pages.Count) return FluidPortOutcome.Refused;
        if (BucketOn(_cell, pages[bucketIndex]) is not { } bucket) return FluidPortOutcome.Uncertain;
        var before = NativeLiquid.Capacity(bucket);
        if (before >= capacityMicroliters) return FluidPortOutcome.Done;
        // Only the capacity tag changes; the bucket and its liquid stay where they are.
        if (NativeLiquid.SetCapacity(bucket, capacityMicroliters)) return FluidPortOutcome.Done;
        return NativeLiquid.Capacity(bucket) == before ? FluidPortOutcome.Refused : FluidPortOutcome.Uncertain;
    }

    /// <inheritdoc />
    public FluidPortOutcome ReleaseBucket(FluidSlotRef slot)
    {
        if (!FluidCellTags.TryReadBindings(_cell, out var binding)) return FluidPortOutcome.Uncertain;
        var pages = binding!.PagesOf(slot.SlotId);
        if (pages.Count == 0) return FluidPortOutcome.Refused;
        if (BucketOn(_cell, pages[pages.Count - 1]) is not { } bucket) return FluidPortOutcome.Uncertain;
        if (!IsKnownEmpty(bucket)) return FluidPortOutcome.Uncertain;

        var next = binding.Release(slot.SlotId, out var freed);
        if (freed == null) return WriteBindings(next);

        // A spare is already kept, so this bucket goes with its page. The bindings no longer name the page before the
        // bucket leaves, and the page indices move with the compaction that removes it.
        if (!WriteBindingsChecked(next)) return FluidPortOutcome.Uncertain;
        var pageInventory = CellPages.PageAt(_cell, freed.Value);
        if (pageInventory == null || !pageInventory.Expel(bucket)) return FluidPortOutcome.Uncertain;
        bucket.Destroy();
        var plan = CellPages.RemoveEmptyPages(_cell, _diagnostics);
        if (plan == null || !plan.Removed.Contains(freed.Value))
        {
            Report("fluid_bucket_page_kept", "An emptied bucket page could not be removed.", null);
            return FluidPortOutcome.Uncertain;
        }

        var moved = next;
        foreach (var removed in plan.Removed.OrderByDescending(index => index)) moved = moved.AfterPageRemoved(removed);
        return WriteBindings(moved);
    }

    /// <summary>Gets the bucket that is the only item on <paramref name="pageIndex"/>, or null.</summary>
    internal static GameItem? BucketOn(GameItem cell, int pageIndex)
    {
        if (pageIndex < 1 || CellPages.PageAt(cell, pageIndex) is not { } page || page.childItems.Count != 1) return null;
        var bucket = page.childItems[0];
        return bucket.identifier == FluidBucketItem.ItemId ? bucket : null;
    }

    /// <summary>Gets whether every page past the anchor holds only a bucket that reads empty.</summary>
    internal static bool HoldsNoLiquid(GameItem cell)
    {
        var pages = CellPages.Pages(cell);
        for (var index = 0; index < pages.Count; index++)
        {
            if (index == 0)
            {
                if (pages[0].childItems.Count != 0) return false;
                continue;
            }

            if (BucketOn(cell, index) is not { } bucket || NativeLiquid.HasUnknownLiquid(bucket) ||
                !NativeLiquid.Read(bucket).IsEmpty) return false;
        }

        return true;
    }

    /// <summary>
    /// Removes the empty buckets of a cell being taken apart, so its housing can return to the anchor page. Refuses,
    /// changing nothing, unless every bucket reads empty.
    /// </summary>
    internal static bool RemoveEmptyBuckets(GameItem cell)
    {
        if (!HoldsNoLiquid(cell)) return false;
        var buckets = new List<(GameGridInventory Page, GameItem Bucket)>();
        var pages = CellPages.Pages(cell);
        for (var index = 1; index < pages.Count; index++) buckets.Add((pages[index], pages[index].childItems[0]));
        if (!FluidCellTags.TryWriteBindings(cell, FluidBucketBinding.None)) return false;
        foreach (var (page, bucket) in buckets)
        {
            if (!page.Expel(bucket)) return false;
            bucket.Destroy();
        }

        return true;
    }

    /// <summary>Reads what each page holds for <see cref="FluidCellAudit"/>, without changing anything.</summary>
    internal static IReadOnlyList<FluidPageFacts> ReadFacts(GameItem cell, LayoutDescriptor layout)
    {
        var facts = new List<FluidPageFacts>(layout.Pages.Count);
        for (var index = 0; index < layout.Pages.Count; index++)
        {
            var roots = CellPages.PageAt(cell, index)?.childItems.Count ?? 0;
            var bucket = BucketOn(cell, index);
            facts.Add(bucket == null
                ? new FluidPageFacts(layout.Pages[index].Kind, roots, false, false, 0, 0)
                : new FluidPageFacts(layout.Pages[index].Kind, roots, true, NativeLiquid.HasUnknownLiquid(bucket),
                    NativeLiquid.Capacity(bucket), NativeLiquid.Read(bucket).Total));
        }

        return facts;
    }

    private static bool Place(GameItem bucket, GameGridInventory page)
    {
        bucket.modifiedShape = new GridShapeBuilder(bucket.modifiedShape).SetPosition(0, 0).Build();
        page.UncheckedAccept(bucket);
        return bucket.parentInventory == page && page.childItems.Count == 1;
    }

    private FluidPortOutcome WriteBindings(FluidBucketBinding binding) =>
        WriteBindingsChecked(binding) ? FluidPortOutcome.Done : FluidPortOutcome.Uncertain;

    private bool WriteBindingsChecked(FluidBucketBinding binding) => FluidCellTags.TryWriteBindings(_cell, binding);

    private void Report(string eventName, string message, Exception? error) =>
        _diagnostics.Once(_cell, LogVerbosity.Error, eventName, message, () => CellLogFields.For(_cell), error);
}

/// <summary>One internal bucket seen as a core endpoint; every write is read back and compared.</summary>
internal sealed class FluidBucketEndpoint : IFluidEndpoint
{
    private readonly GameItem _bucket;

    internal FluidBucketEndpoint(GameItem bucket)
    {
        _bucket = bucket ?? throw new ArgumentNullException(nameof(bucket));
    }

    public FluidMixture Read() => NativeLiquid.Read(_bucket);

    public long GetCapacity() => NativeLiquid.Capacity(_bucket);

    public FluidWriteOutcome Write(FluidMixture next)
    {
        if (next == null) throw new ArgumentNullException(nameof(next));
        if (!NativeLiquid.Write(_bucket, next)) return FluidWriteOutcome.Refused;
        var read = NativeLiquid.Read(_bucket);
        return read.SameAmounts(next) ? FluidWriteOutcome.Written : FluidWriteOutcome.Mismatch;
    }
}
