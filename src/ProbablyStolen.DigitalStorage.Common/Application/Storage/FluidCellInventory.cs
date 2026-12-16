using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Application.Storage;

/// <summary>
/// One fluid storage cell: rule slots, each with as many internal buckets as its liquid needs. Billing charges a type
/// cost per slot that holds liquid plus one byte per 100 mL of the cell total. Every operation reads the buckets again through
/// <see cref="IFluidBucketPort"/>; amounts are never kept between calls.
/// </summary>
public sealed class FluidCellInventory : IStorageCell, IFluidStorage
{
    private readonly FluidCellUsage _usage;
    private readonly FluidPartitionConfig _partition;
    private readonly IFluidBucketPort _buckets;
    private readonly CellWriteState _state;
    private readonly long _slotQuota;

    /// <summary>Creates the inventory over a partition read for this operation.</summary>
    public FluidCellInventory(FluidCellUsage usage, FluidPartitionConfig partition, IFluidBucketPort buckets,
        CellWriteState state, IUpgradeInventory? upgrades = null)
    {
        _usage = usage ?? throw new ArgumentNullException(nameof(usage));
        _partition = partition ?? throw new ArgumentNullException(nameof(partition));
        _buckets = buckets ?? throw new ArgumentNullException(nameof(buckets));
        _state = state;
        _slotQuota = upgrades?.IsInstalled(CellModuleKind.EqualDistribution) == true
            ? EqualDistribution.Quota(FluidCellCapacityPolicy.Instance, usage.GetTier(),
                partition.IsEmpty ? partition.Capacity : partition.Slots.Count, partition.Capacity)
            : long.MaxValue;
    }

    /// <summary>Gets the byte capacity.</summary>
    public long GetTotalBytes() => _usage.GetBytes();

    /// <summary>Gets the bytes used by the slots that hold liquid and their total volume.</summary>
    public long GetUsedBytes()
    {
        var read = ReadAll();
        return _usage.UsedBytes(Filled(read), Volume(read), GetTotalTypes());
    }

    /// <summary>Gets the free bytes; never negative.</summary>
    public long GetFreeBytes() => Math.Max(0, checked(GetTotalBytes() - GetUsedBytes()));

    /// <summary>Gets the effective type and rule slot limit.</summary>
    public int GetTotalTypes() => _partition.Capacity;

    /// <inheritdoc />
    public CellState GetStatus()
    {
        var read = ReadAll();
        var filled = Filled(read);
        if (filled == 0) return CellState.Empty;
        var volume = Volume(read);
        if (_slotQuota == long.MaxValue && _usage.FreeMicrolitres(filled, volume, true, GetTotalTypes()) > 0)
            return CellState.NotEmpty;
        if (read.Any(slot => slot.Contents.IsEmpty && Room(slot, filled, volume).Room > 0)) return CellState.NotEmpty;
        return read.Any(slot => Room(slot, filled, volume).Room > 0) ? CellState.TypesFull : CellState.Full;
    }

    /// <inheritdoc />
    public KeyType GetKeyType() => KeyType.Fluids();

    /// <inheritdoc />
    public void Persist()
    {
    }

    /// <inheritdoc />
    public bool IsPreferredStorageFor(FluidMixture what, IActionSource source)
    {
        if (what == null) throw new ArgumentNullException(nameof(what));
        if (_state == CellWriteState.ExtractOnly) return false;
        return TryReadAll()?.Any(slot => FluidRuleMatcher.Accepts(slot.Rule, what) && IsPreferred(slot, what)) == true;
    }

    /// <inheritdoc />
    public FluidInsertResult Insert(FluidMixture offered, long maxAmount, FluidSlotRef? target, bool mayMix,
        Actionable mode, IActionSource source)
    {
        if (offered == null) throw new ArgumentNullException(nameof(offered));
        if (maxAmount <= 0) throw new ArgumentOutOfRangeException(nameof(maxAmount), maxAmount, "Insert at least one microlitre.");
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (_state == CellWriteState.ExtractOnly) return FluidInsertResult.Nothing(target, FluidStoreReason.ReadOnly);

        var read = TryReadAll();
        if (read == null) return FluidInsertResult.Nothing(target, FluidStoreReason.Uncertain);
        if (target is { } wanted && read.All(slot => slot.Rule.SlotId != wanted.SlotId))
            return FluidInsertResult.Nothing(target, FluidStoreReason.UnknownSlot);

        var candidates = Candidates(read, offered, target, mayMix);
        if (candidates.Count == 0) return FluidInsertResult.Nothing(target, FluidStoreReason.Mismatch);

        var filled = Filled(read);
        var volume = Volume(read);
        var wantedAmount = Math.Min(maxAmount, offered.Total);
        FluidStoreReason? blocked = null;
        foreach (var slot in candidates)
        {
            var (room, limit) = Room(slot, filled, volume);
            if (room <= 0)
            {
                blocked ??= limit;
                continue;
            }

            var amount = Math.Min(wantedAmount, room);
            var reason = amount < wantedAmount ? limit : FluidStoreReason.None;
            var slotRef = new FluidSlotRef(slot.Rule.SlotId);
            if (mode == Actionable.Simulate)
                return new FluidInsertResult(FluidSplitter.Take(offered, amount), slotRef, reason);
            return InsertInto(slot, slotRef, offered, amount, reason);
        }

        return FluidInsertResult.Nothing(target ?? new FluidSlotRef(candidates[0].Rule.SlotId),
            blocked ?? FluidStoreReason.Capacity);
    }

    /// <inheritdoc />
    public FluidExtractResult Extract(FluidSlotRef slot, long amount, Actionable mode, IActionSource source)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "Extract at least one microlitre.");
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (_partition.Find(slot.SlotId) == null) return FluidExtractResult.Nothing(FluidStoreReason.UnknownSlot);

        var buckets = FluidSlotBuckets.TryOpen(_buckets, slot);
        if (buckets == null) return FluidExtractResult.Nothing(FluidStoreReason.Uncertain);
        var contents = buckets.Contents;
        if (contents.IsEmpty) return FluidExtractResult.Nothing(FluidStoreReason.Empty);

        var moved = FluidSplitter.Take(contents, amount);
        var reason = amount > contents.Total ? FluidStoreReason.Empty : FluidStoreReason.None;
        if (mode == Actionable.Simulate) return new FluidExtractResult(moved, reason);

        var left = contents.Minus(moved);
        var write = buckets.Store(left.IsEmpty ? FluidMixture.Empty : left);
        // Keep delivering a confirmed extraction even when an emptied bucket could not be released.
        if (write.Stored) return new FluidExtractResult(moved, write.Reason == FluidStoreReason.None ? reason : write.Reason);
        return FluidExtractResult.Nothing(write.Reason, write.LiquidUncertain, write.CellChanged);
    }

    /// <inheritdoc />
    public void GetAvailableBuckets(ICollection<FluidBucketView> output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        foreach (var slot in (TryReadAll() ?? Array.Empty<SlotRead>()).Where(slot => !slot.Contents.IsEmpty))
            output.Add(new FluidBucketView(slot.Rule, slot.Contents, slot.Capacity, slot.Buckets));
    }

    /// <inheritdoc />
    public string GetDescription() => $"{_usage.GetTier().Name} fluid storage cell";

    private FluidInsertResult InsertInto(SlotRead slot, FluidSlotRef slotRef, FluidMixture offered, long amount,
        FluidStoreReason reason)
    {
        // The bulk snapshot is for reads only. Resolve the target against the live bindings before writing.
        var buckets = FluidSlotBuckets.TryOpen(_buckets, slotRef);
        if (buckets == null || buckets.Count != slot.Buckets || !buckets.Contents.Equals(slot.Contents))
            return FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain);

        var current = buckets.Contents;
        var moved = FluidSplitter.Take(offered, amount);
        var next = current.Plus(moved)
            .WithTemperature(FluidTemperature.Mix(current, moved))
            .WithLabels(FluidLabelRules.OnReceive(current.Labels, current.IsEmpty, offered.Labels));
        var write = buckets.Store(next);
        if (write.Stored)
            return new FluidInsertResult(moved, slotRef, write.Reason == FluidStoreReason.None ? reason : write.Reason, cellChanged: true);
        return FluidInsertResult.Nothing(slotRef, write.Reason, write.LiquidUncertain, write.CellChanged);
    }

    // Room in one slot: the cell's bytes, the type cost of a first fill and the equal distribution quota bound it.
    private (long Room, FluidStoreReason Limit) Room(SlotRead slot, int filled, long volume)
    {
        var isNew = slot.Contents.IsEmpty;
        if (isNew && (filled >= GetTotalTypes() || _usage.UsedBytes(filled + 1, volume, GetTotalTypes()) > _usage.GetBytes()))
            return (0, FluidStoreReason.TypeLimit);
        var byBytes = _usage.FreeMicrolitres(filled, volume, isNew, GetTotalTypes());
        var byQuota = Math.Max(0, _slotQuota - slot.Contents.Total);
        return byQuota < byBytes ? (byQuota, FluidStoreReason.DistributionQuota) : (byBytes, FluidStoreReason.Capacity);
    }

    // Preferred slots come first, filled before empty. A slot without conditions that holds other liquids is last, so
    // liquids only mix there when nothing else has room. Panel order breaks ties; a target narrows it to one slot,
    // which the player chose, so it may mix.
    private static List<SlotRead> Candidates(IReadOnlyList<SlotRead> read, FluidMixture offered, FluidSlotRef? target,
        bool mayMix) => read
        .Where(slot => target == null || slot.Rule.SlotId == target.Value.SlotId)
        .Where(slot => FluidRuleMatcher.Accepts(slot.Rule, offered))
        .Select((slot, order) => (Slot: slot, Rank: Rank(slot, offered), Order: order))
        .Where(entry => mayMix || target != null || entry.Rank != MixingRank)
        .OrderBy(entry => entry.Rank)
        .ThenBy(entry => entry.Order)
        .Select(entry => entry.Slot)
        .ToList();

    private const int MixingRank = 3;

    private static int Rank(SlotRead slot, FluidMixture offered)
    {
        if (IsPreferred(slot, offered)) return slot.Contents.IsEmpty ? 1 : 0;
        return slot.Contents.IsEmpty ? 2 : MixingRank;
    }

    // A slot whose conditions name what it takes is preferred for every batch it accepts; one without conditions only
    // when it already holds the same liquids as the batch.
    private static bool IsPreferred(SlotRead slot, FluidMixture offered) =>
        slot.Rule.IsPartitioned || !slot.Contents.IsEmpty && slot.Contents.SameLiquids(offered);

    private IReadOnlyList<SlotRead> ReadAll() => TryReadAll() ?? throw new InvalidOperationException("Fluid bindings could not be read.");

    private IReadOnlyList<SlotRead>? TryReadAll()
    {
        try
        {
            if (!_buckets.TryOpenSnapshot(out var snapshot)) return null;
            return _partition.Slots.Select(rule =>
            {
                var buckets = snapshot.TryGetValue(rule.SlotId, out var bound) ? bound : Array.Empty<IFluidEndpoint>();
                return new SlotRead(rule, buckets.Count, FluidBucketSplit.Combine(buckets.Select(bucket => bucket.Read())),
                    buckets.Aggregate(0L, (sum, bucket) => checked(sum + bucket.GetCapacity())));
            }).ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int Filled(IReadOnlyList<SlotRead> read) => read.Count(slot => !slot.Contents.IsEmpty);

    private static long Volume(IReadOnlyList<SlotRead> read) => read.Aggregate(0L, (sum, slot) => checked(sum + slot.Contents.Total));

    private sealed class SlotRead
    {
        internal SlotRead(FluidRuleSlot rule, int buckets, FluidMixture contents, long capacity)
        {
            Rule = rule;
            Buckets = buckets;
            Contents = contents;
            Capacity = capacity;
        }

        internal FluidRuleSlot Rule { get; }
        internal int Buckets { get; }
        internal FluidMixture Contents { get; }
        internal long Capacity { get; }
    }
}
