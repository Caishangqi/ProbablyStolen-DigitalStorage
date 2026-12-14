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
/// One fluid storage cell: rule slots, each with at most one internal bucket. Billing charges a type cost per slot that
/// holds liquid plus one byte per 100 mL of the cell total. Every operation reads the buckets again through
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
        return TryReadAll()?.Any(slot => !slot.Contents.IsEmpty && FluidRuleMatcher.Accepts(slot.Rule, what)) == true;
    }

    /// <inheritdoc />
    public FluidInsertResult Insert(FluidMixture offered, long maxAmount, FluidSlotRef? target, Actionable mode,
        IActionSource source)
    {
        if (offered == null) throw new ArgumentNullException(nameof(offered));
        if (maxAmount <= 0) throw new ArgumentOutOfRangeException(nameof(maxAmount), maxAmount, "Insert at least one microlitre.");
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (_state == CellWriteState.ExtractOnly) return FluidInsertResult.Nothing(target, FluidStoreReason.ReadOnly);

        var read = TryReadAll();
        if (read == null) return FluidInsertResult.Nothing(target, FluidStoreReason.Uncertain);
        if (target is { } wanted && read.All(slot => slot.Rule.SlotId != wanted.SlotId))
            return FluidInsertResult.Nothing(target, FluidStoreReason.UnknownSlot);

        var candidates = Candidates(read, offered, target);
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

        IFluidEndpoint? endpoint;
        FluidMixture contents;
        try
        {
            if (!_buckets.TryOpen(slot, out endpoint)) return FluidExtractResult.Nothing(FluidStoreReason.Uncertain);
            contents = endpoint?.Read() ?? FluidMixture.Empty;
        }
        catch (Exception)
        {
            return FluidExtractResult.Nothing(FluidStoreReason.Uncertain);
        }
        if (endpoint == null || contents.IsEmpty) return FluidExtractResult.Nothing(FluidStoreReason.Empty);

        var moved = FluidSplitter.Take(contents, amount);
        var reason = amount > contents.Total ? FluidStoreReason.Empty : FluidStoreReason.None;
        if (mode == Actionable.Simulate) return new FluidExtractResult(moved, reason);

        var left = contents.Minus(moved);
        var next = left.IsEmpty ? FluidMixture.Empty : left;
        switch (WriteLiquid(endpoint, next))
        {
            case FluidWriteOutcome.Refused:
                return FluidExtractResult.Nothing(FluidStoreReason.Refused);
            case FluidWriteOutcome.Mismatch:
                return FluidExtractResult.Nothing(FluidStoreReason.Uncertain, liquidWriteUncertain: true);
        }

        if (next.IsEmpty)
        {
            // Keep delivering the confirmed extraction even when release fails after the liquid is gone.
            try
            {
                if (!endpoint.Read().IsEmpty || _buckets.ReleaseBucket(slot) == FluidPortOutcome.Uncertain)
                    return new FluidExtractResult(moved, FluidStoreReason.Uncertain);
            }
            catch (Exception)
            {
                return new FluidExtractResult(moved, FluidStoreReason.Uncertain);
            }
        }
        return new FluidExtractResult(moved, reason);
    }

    /// <inheritdoc />
    public void GetAvailableBuckets(ICollection<FluidBucketView> output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        foreach (var slot in (TryReadAll() ?? Array.Empty<SlotRead>()).Where(slot => !slot.Contents.IsEmpty))
            output.Add(new FluidBucketView(slot.Rule, slot.Contents, slot.Capacity));
    }

    /// <inheritdoc />
    public string GetDescription() => $"{_usage.GetTier().Name} fluid storage cell";

    private FluidInsertResult InsertInto(SlotRead slot, FluidSlotRef slotRef, FluidMixture offered, long amount,
        FluidStoreReason reason)
    {
        IFluidEndpoint? endpoint;
        FluidMixture current;
        var bound = false;
        var cellChanged = false;
        try
        {
            // The bulk snapshot is for reads only. Resolve the target against the live bindings before writing.
            if (!_buckets.TryOpen(slotRef, out endpoint) || (endpoint != null) != slot.IsBound)
                return FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain);
            if (endpoint == null)
            {
                var outcome = _buckets.BindSpare(slotRef);
                if (outcome == FluidPortOutcome.NoSpare)
                {
                    outcome = _buckets.AllocateBucket(slotRef);
                    cellChanged = outcome == FluidPortOutcome.Done;
                }
                if (outcome != FluidPortOutcome.Done) return FluidInsertResult.Nothing(slotRef, PortReason(outcome));
                bound = true;
                if (!_buckets.TryOpen(slotRef, out endpoint) || endpoint == null)
                    return FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain);
            }

            current = endpoint.Read();
            if (!current.Equals(slot.Contents)) return FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain);
            var after = checked(current.Total + amount);
            if (after > endpoint.GetCapacity())
            {
                var grown = _buckets.EnsureCapacity(slotRef, FluidBucketCapacity.StepFor(after));
                if (grown == FluidPortOutcome.Uncertain || !_buckets.TryOpen(slotRef, out endpoint) || endpoint == null ||
                    !endpoint.Read().Equals(current)) return FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain);
                cellChanged |= grown == FluidPortOutcome.Done;
                var fits = Math.Max(0, endpoint.GetCapacity() - current.Total);
                if (fits < amount)
                {
                    amount = fits;
                    reason = FluidStoreReason.BucketFull;
                }

                if (amount == 0) return Abandon(slotRef, endpoint, bound, cellChanged, FluidStoreReason.BucketFull);
            }
        }
        catch (Exception)
        {
            // A setup failure can affect the record, but the source liquid has not reached a bucket.
            return FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain);
        }

        var moved = FluidSplitter.Take(offered, amount);
        var next = current.Plus(moved)
            .WithTemperature(FluidTemperature.Mix(current, moved))
            .WithLabels(FluidLabelRules.OnReceive(current.Labels, current.IsEmpty, offered.Labels));
        return WriteLiquid(endpoint, next) switch
        {
            FluidWriteOutcome.Written => new FluidInsertResult(moved, slotRef, reason, cellChanged: true),
            FluidWriteOutcome.Refused => Abandon(slotRef, endpoint, bound, cellChanged, FluidStoreReason.Refused),
            _ => FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain, liquidWriteUncertain: true)
        };
    }

    private static FluidWriteOutcome WriteLiquid(IFluidEndpoint endpoint, FluidMixture next)
    {
        try
        {
            return endpoint.Write(next);
        }
        catch (Exception)
        {
            return FluidWriteOutcome.Mismatch;
        }
    }

    // A bucket bound for this insertion goes back once it reads back empty, so a refused first fill does not leave
    // the slot holding an empty bucket.
    private FluidInsertResult Abandon(FluidSlotRef slotRef, IFluidEndpoint endpoint, bool bound, bool cellChanged,
        FluidStoreReason reason)
    {
        try
        {
            if (!bound || (endpoint.Read().IsEmpty && _buckets.ReleaseBucket(slotRef) == FluidPortOutcome.Done))
                return FluidInsertResult.Nothing(slotRef, reason, cellChanged: cellChanged);
        }
        catch (Exception)
        {
            // The liquid write was refused. An unverified structural change still requires protection.
        }
        return FluidInsertResult.Nothing(slotRef, FluidStoreReason.Uncertain);
    }

    private static FluidStoreReason PortReason(FluidPortOutcome outcome) => outcome switch
    {
        FluidPortOutcome.Uncertain => FluidStoreReason.Uncertain,
        FluidPortOutcome.NoSpare => FluidStoreReason.TypeLimit,
        _ => FluidStoreReason.Refused
    };

    // Room in one slot: the cell's bytes, the type cost of a first fill and the largest bucket all bound it.
    private (long Room, FluidStoreReason Limit) Room(SlotRead slot, int filled, long volume)
    {
        var isNew = slot.Contents.IsEmpty;
        if (isNew && (filled >= GetTotalTypes() || _usage.UsedBytes(filled + 1, volume, GetTotalTypes()) > _usage.GetBytes()))
            return (0, FluidStoreReason.TypeLimit);
        var byBytes = _usage.FreeMicrolitres(filled, volume, isNew, GetTotalTypes());
        var byBucket = Math.Max(0, FluidBucketCapacity.SafeMaximum - slot.Contents.Total);
        var byQuota = Math.Max(0, _slotQuota - slot.Contents.Total);
        if (byQuota < Math.Min(byBytes, byBucket)) return (byQuota, FluidStoreReason.DistributionQuota);
        return byBucket < byBytes ? (byBucket, FluidStoreReason.BucketFull) : (byBytes, FluidStoreReason.Capacity);
    }

    // Slots that already hold liquid come first, then empty ones, each in panel order; a target narrows it to one.
    private static List<SlotRead> Candidates(IReadOnlyList<SlotRead> read, FluidMixture offered, FluidSlotRef? target)
    {
        var matching = read
            .Where(slot => target == null || slot.Rule.SlotId == target.Value.SlotId)
            .Where(slot => FluidRuleMatcher.Accepts(slot.Rule, offered))
            .ToList();
        return matching.Where(slot => !slot.Contents.IsEmpty).Concat(matching.Where(slot => slot.Contents.IsEmpty)).ToList();
    }

    private IReadOnlyList<SlotRead> ReadAll() => TryReadAll() ?? throw new InvalidOperationException("Fluid bindings could not be read.");

    private IReadOnlyList<SlotRead>? TryReadAll()
    {
        try
        {
            if (!_buckets.TryOpenSnapshot(out var endpoints)) return null;
            return _partition.Slots.Select(rule =>
            {
                endpoints.TryGetValue(rule.SlotId, out var endpoint);
                return new SlotRead(rule, endpoint != null, endpoint?.Read() ?? FluidMixture.Empty, endpoint?.GetCapacity() ?? 0);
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
        internal SlotRead(FluidRuleSlot rule, bool isBound, FluidMixture contents, long capacity)
        {
            Rule = rule;
            IsBound = isBound;
            Contents = contents;
            Capacity = capacity;
        }

        internal FluidRuleSlot Rule { get; }
        internal bool IsBound { get; }
        internal FluidMixture Contents { get; }
        internal long Capacity { get; }
    }
}
