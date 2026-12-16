using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Application.Storage;

/// <summary>What one <see cref="FluidSlotBuckets.Store"/> did.</summary>
internal readonly struct FluidSlotWrite
{
    private FluidSlotWrite(bool stored, FluidStoreReason reason, bool liquidUncertain, bool cellChanged)
    {
        Stored = stored;
        Reason = reason;
        LiquidUncertain = liquidUncertain;
        CellChanged = cellChanged;
    }

    /// <summary>Gets whether the slot was read back holding the requested contents.</summary>
    internal bool Stored { get; }

    /// <summary>
    /// Gets why the write failed. A stored write reports <see cref="FluidStoreReason.Uncertain"/> when a bucket it emptied
    /// could not be released, and <see cref="FluidStoreReason.None"/> otherwise.
    /// </summary>
    internal FluidStoreReason Reason { get; }

    /// <summary>Gets whether a liquid write may have changed a bucket without being confirmed.</summary>
    internal bool LiquidUncertain { get; }

    /// <summary>Gets whether the cell changed, even though the requested contents were not stored.</summary>
    internal bool CellChanged { get; }

    internal static FluidSlotWrite Done(FluidStoreReason reason) => new(true, reason, false, true);

    internal static FluidSlotWrite Failed(FluidStoreReason reason, bool cellChanged, bool liquidUncertain = false) =>
        new(false, reason, liquidUncertain, cellChanged && reason != FluidStoreReason.Uncertain);
}

/// <summary>
/// The buckets of one rule slot, opened against the live bindings for one write. The slot's liquid lies in its buckets
/// as <see cref="FluidBucketSplit"/> spreads it, so a write first adds or grows the buckets the new contents need,
/// then writes every bucket and reads it back, and last releases the buckets left empty.
/// </summary>
internal sealed class FluidSlotBuckets
{
    private readonly IFluidBucketPort _port;
    private readonly FluidSlotRef _slot;
    private readonly FluidMixture[] _held;
    private IReadOnlyList<IFluidEndpoint> _buckets;

    private FluidSlotBuckets(IFluidBucketPort port, FluidSlotRef slot, IReadOnlyList<IFluidEndpoint> buckets)
    {
        _port = port;
        _slot = slot;
        _buckets = buckets;
        _held = buckets.Select(bucket => bucket.Read()).ToArray();
        Contents = FluidBucketSplit.Combine(_held);
    }

    /// <summary>Gets what the slot's buckets hold together.</summary>
    internal FluidMixture Contents { get; }

    /// <summary>Gets how many buckets the slot has.</summary>
    internal int Count => _held.Length;

    /// <summary>Opens and reads a slot's buckets; null when they cannot be read.</summary>
    internal static FluidSlotBuckets? TryOpen(IFluidBucketPort port, FluidSlotRef slot)
    {
        try
        {
            return port.TryOpen(slot, out var buckets) ? new FluidSlotBuckets(port, slot, buckets) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Makes the slot hold <paramref name="next"/>; on failure the buckets keep what they held.</summary>
    internal FluidSlotWrite Store(FluidMixture next)
    {
        if (next == null) throw new ArgumentNullException(nameof(next));
        var count = FluidBucketSplit.CountFor(next.Total);
        var parts = FluidBucketSplit.Split(next, count);
        var added = 0;
        var changed = false;
        try
        {
            while (_held.Length + added < count)
            {
                var outcome = _port.BindSpare(_slot);
                if (outcome == FluidPortOutcome.NoSpare)
                {
                    outcome = _port.AllocateBucket(_slot);
                    changed |= outcome == FluidPortOutcome.Done;
                }

                if (outcome == FluidPortOutcome.Uncertain) return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed);
                if (outcome != FluidPortOutcome.Done) return Undo(added, changed, FluidStoreReason.Refused);
                added++;
            }

            if (added > 0 && !Reopen(added)) return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed);
            var grew = false;
            for (var index = 0; index < count; index++)
            {
                if (_buckets[index].GetCapacity() >= parts[index].Total) continue;
                var outcome = _port.EnsureCapacity(_slot, index, FluidBucketCapacity.StepFor(parts[index].Total));
                if (outcome == FluidPortOutcome.Uncertain) return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed);
                if (outcome != FluidPortOutcome.Done) return Undo(added, changed, FluidStoreReason.BucketFull);
                changed = grew = true;
            }

            if (grew && !Reopen(added)) return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed);
            if (Enumerable.Range(0, count).Any(index => _buckets[index].GetCapacity() < parts[index].Total))
                return Undo(added, changed, FluidStoreReason.BucketFull);
        }
        catch (Exception)
        {
            // A setup failure can affect the record, but no liquid has been written yet.
            return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed);
        }

        var before = Enumerable.Range(0, _buckets.Count).Select(Held).ToArray();
        var after = Enumerable.Range(0, _buckets.Count).Select(index => index < count ? parts[index] : FluidMixture.Empty).ToArray();
        for (var index = 0; index < after.Length; index++)
        {
            if (before[index].Equals(after[index])) continue;
            switch (Write(_buckets[index], after[index]))
            {
                case FluidWriteOutcome.Refused:
                    return RollBack(index, before, after) ? Undo(added, changed, FluidStoreReason.Refused)
                        : FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed, liquidUncertain: true);
                case FluidWriteOutcome.Mismatch:
                    return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed, liquidUncertain: true);
            }
        }

        return FluidSlotWrite.Done(ReleaseEmptied(count));
    }

    private FluidMixture Held(int index) => index < _held.Length ? _held[index] : FluidMixture.Empty;

    // Buckets bound since the slot was opened must sit after the old ones and read empty; the old ones must not change.
    private bool Reopen(int added)
    {
        if (!_port.TryOpen(_slot, out var buckets) || buckets.Count != _held.Length + added) return false;
        for (var index = 0; index < buckets.Count; index++)
        {
            var read = buckets[index].Read();
            if (index < _held.Length ? !read.Equals(_held[index]) : !read.IsEmpty) return false;
        }

        _buckets = buckets;
        return true;
    }

    // Puts back what the buckets before the refused one held; true when every one, the refused bucket included,
    // reads back as before.
    private bool RollBack(int refused, IReadOnlyList<FluidMixture> before, IReadOnlyList<FluidMixture> after)
    {
        for (var index = 0; index < refused; index++)
        {
            if (before[index].Equals(after[index])) continue;
            if (Write(_buckets[index], before[index]) != FluidWriteOutcome.Written) return false;
        }

        try
        {
            return _buckets[refused].Read().Equals(before[refused]);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Buckets bound for this write go back once they read empty, so a refused write leaves the slot as it was.
    private FluidSlotWrite Undo(int added, bool changed, FluidStoreReason reason)
    {
        try
        {
            for (var index = 0; index < added; index++)
                if (_port.ReleaseBucket(_slot) != FluidPortOutcome.Done)
                    return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed);
            return FluidSlotWrite.Failed(reason, changed);
        }
        catch (Exception)
        {
            return FluidSlotWrite.Failed(FluidStoreReason.Uncertain, changed);
        }
    }

    // The liquid is already confirmed where it belongs; a failed release only leaves an empty bucket to protect.
    private FluidStoreReason ReleaseEmptied(int count)
    {
        try
        {
            for (var index = _buckets.Count - 1; index >= count; index--)
            {
                if (!_buckets[index].Read().IsEmpty) return FluidStoreReason.Uncertain;
                var outcome = _port.ReleaseBucket(_slot);
                if (outcome == FluidPortOutcome.Uncertain) return FluidStoreReason.Uncertain;
                // A refused release keeps the empty bucket bound, and the slot's next write uses it again.
                if (outcome != FluidPortOutcome.Done) break;
            }

            return FluidStoreReason.None;
        }
        catch (Exception)
        {
            return FluidStoreReason.Uncertain;
        }
    }

    private static FluidWriteOutcome Write(IFluidEndpoint bucket, FluidMixture next)
    {
        try
        {
            return bucket.Write(next);
        }
        catch (Exception)
        {
            return FluidWriteOutcome.Mismatch;
        }
    }
}
