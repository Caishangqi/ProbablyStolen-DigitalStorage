using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>Why one transfer of an export run stopped.</summary>
public enum ExportStop
{
    /// <summary>The transfer moved what it was asked to.</summary>
    None,

    /// <summary>The network has no more of the key.</summary>
    SourceEmpty,

    /// <summary>The transfer reached the units it was allowed to move.</summary>
    LimitReached,

    /// <summary>The target has no room for the next root item.</summary>
    Room,

    /// <summary>A move could not be confirmed; the slot stops for this run.</summary>
    Failed,

    /// <summary>The network went offline; the whole run stops.</summary>
    Offline,
}

/// <summary>What one transfer moved and why it stopped.</summary>
public readonly struct ExportStep
{
    /// <summary>Creates a step.</summary>
    public ExportStep(int pieces, long units, ExportStop stop, long stuckUnits = 0)
    {
        Pieces = Math.Max(0, pieces);
        Units = Math.Max(0, units);
        Stop = stop;
        StuckUnits = Math.Max(0, stuckUnits);
    }

    /// <summary>Gets the root items the target confirmed.</summary>
    public int Pieces { get; }

    /// <summary>Gets the units that left the network.</summary>
    public long Units { get; }

    /// <summary>Gets why the transfer stopped.</summary>
    public ExportStop Stop { get; }

    /// <summary>Gets the units taken out that did not fit and went back to the network.</summary>
    public long StuckUnits { get; }
}

/// <summary>One usable slot of an export bus as a run sees it.</summary>
public sealed class ExportSlotInput
{
    /// <summary>Creates a slot input.</summary>
    public ExportSlotInput(int ordinal, BusFilter filter, IItemAttributeSource attributes, IBusQuantityPolicySource policies)
    {
        if (ordinal < 0) throw new ArgumentOutOfRangeException(nameof(ordinal));
        Ordinal = ordinal;
        Filter = filter ?? throw new ArgumentNullException(nameof(filter));
        Attributes = attributes ?? throw new ArgumentNullException(nameof(attributes));
        Policies = policies ?? throw new ArgumentNullException(nameof(policies));
    }

    /// <summary>Gets the slot ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the slot's whole filter, which every key must also pass.</summary>
    public BusFilter Filter { get; }

    /// <summary>Gets the attribute source the slot's rules read.</summary>
    public IItemAttributeSource Attributes { get; }

    /// <summary>Gets the quantity limits of the bus's item rules.</summary>
    public IBusQuantityPolicySource Policies { get; }
}

/// <summary>What one export run did.</summary>
public sealed class ExportBusRun
{
    /// <summary>Creates a run result.</summary>
    public ExportBusRun(IReadOnlyDictionary<int, BusRunResult> results, bool didWork, bool hasMore)
    {
        Results = results;
        DidWork = didWork;
        HasMore = hasMore;
    }

    /// <summary>Gets the result of each slot the run reached.</summary>
    public IReadOnlyDictionary<int, BusRunResult> Results { get; }

    /// <summary>Gets whether anything moved.</summary>
    public bool DidWork { get; }

    /// <summary>Gets whether the run stopped because its budget ran out, so more may be waiting.</summary>
    public bool HasMore { get; }
}

/// <summary>Runs matching network items through export slots, applying quantity limits and per-visit scheduling.</summary>
public static class ExportBusWork
{
    /// <summary>The localization key of a slot whose move could not be confirmed.</summary>
    public const string FailedReason = "bus_run_failed";

    /// <summary>The localization key of a slot whose target had no room.</summary>
    public const string RoomReason = "bus_export_target_full";

    /// <summary>Visits item rules before global rules, using each list's scheduling mode.</summary>
    /// <param name="slots">The usable slots in ordinal order.</param>
    /// <param name="mode">The bus's scheduling mode.</param>
    /// <param name="cursor">Where a round-robin run starts; moved on after the run.</param>
    /// <param name="random">Picks the start of a random run.</param>
    /// <param name="context">The run's budget of root items.</param>
    /// <param name="stock">The network's units, booked as the run moves them.</param>
    /// <param name="latch">The destination refill state for this run.</param>
    /// <param name="targetUnits">Reads current units in a slot target; null means the count is unavailable.</param>
    /// <param name="transfer">
    /// Moves up to the given root items and units of a key into a slot's target and reports what left the network.
    /// </param>
    public static ExportBusRun Run(IReadOnlyList<ExportSlotInput> slots, BusSchedulingMode mode, BusScheduleCursor cursor,
        Random random, BusTransferContext context, ExportStock stock, RestockLatch latch, Func<int, string, long?> targetUnits,
        Func<int, ItemKey, int, long, ExportStep> transfer)
    {
        if (slots == null) throw new ArgumentNullException(nameof(slots));
        if (cursor == null) throw new ArgumentNullException(nameof(cursor));
        if (random == null) throw new ArgumentNullException(nameof(random));
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (stock == null) throw new ArgumentNullException(nameof(stock));
        if (latch == null) throw new ArgumentNullException(nameof(latch));
        if (targetUnits == null) throw new ArgumentNullException(nameof(targetUnits));
        if (transfer == null) throw new ArgumentNullException(nameof(transfer));

        var tallies = new Dictionary<int, SlotTally>();
        var run = new RunState(mode, cursor, random, context, stock, latch, targetUnits, transfer);
        var order = BusScheduler.Order(mode, slots.Count, cursor.Slot, random).ToArray();
        var cut = new Dictionary<int, List<(int Entry, List<ItemKey> Keys)>>();
        var lastWorkedSlot = -1;
        foreach (var index in order)
        {
            if (run.Offline || !context.HasOperationsLeft) break;
            var slot = slots[index];
            var tally = tallies[slot.Ordinal] = new SlotTally();
            var moved = tally.Moved;
            if (RunSlot(slot, run, tally) is { Count: > 0 } keys) cut[slot.Ordinal] = keys;
            if (tally.Moved > moved) lastWorkedSlot = index;
        }

        // A per-visit limit yields to other slots, then resumes if more items can move.
        while (cut.Count > 0 && !run.Offline && context.HasOperationsLeft)
        {
            var next = new Dictionary<int, List<(int Entry, List<ItemKey> Keys)>>();
            foreach (var index in order)
            {
                var slot = slots[index];
                if (run.Offline || !context.HasOperationsLeft) break;
                if (!cut.TryGetValue(slot.Ordinal, out var visits)) continue;
                var tally = tallies[slot.Ordinal];
                var again = new List<(int Entry, List<ItemKey> Keys)>();
                foreach (var visit in visits)
                {
                    if (tally.Failed || run.Offline || !context.HasOperationsLeft) break;
                    var moved = tally.Moved;
                    if (RunVisit(slot, visit.Keys, run, tally) is { Count: > 0 } retry)
                        again.Add((visit.Entry, retry));
                    if (tally.Moved > moved)
                    {
                        lastWorkedSlot = index;
                        tally.LastWorkedEntry = visit.Entry;
                    }
                }

                if (again.Count > 0) next[slot.Ordinal] = again;
            }

            cut = next;
        }

        foreach (var (ordinal, tally) in tallies)
        {
            cursor.SetEntry(ordinal, mode == BusSchedulingMode.RoundRobin && tally.LastWorkedEntry >= 0
                ? BusScheduler.Advance(mode, tally.LastWorkedEntry, 1, tally.EntryCount, true)
                : BusScheduler.Advance(mode, tally.EntryPosition, 0, tally.EntryCount, false));
        }

        cursor.Slot = mode == BusSchedulingMode.RoundRobin && lastWorkedSlot >= 0
            ? BusScheduler.Advance(mode, lastWorkedSlot, 1, slots.Count, true)
            : BusScheduler.Advance(mode, cursor.Slot, 0, slots.Count, false);
        var results = tallies.ToDictionary(entry => entry.Key, entry => entry.Value.Result(context, run.Offline));
        return new ExportBusRun(results, context.HasDoneWork, context.HasDoneWork && !context.HasOperationsLeft);
    }

    private static List<(int Entry, List<ItemKey> Keys)> RunSlot(ExportSlotInput slot, RunState run, SlotTally tally)
    {
        var entries = new List<PartitionRule>(slot.Filter.ItemRules.Count + slot.Filter.GlobalRules.Count);
        entries.AddRange(slot.Filter.ItemRules);
        entries.AddRange(slot.Filter.GlobalRules);
        var handled = new HashSet<ItemKey>();
        var cut = new List<(int Entry, List<ItemKey> Keys)>();
        var position = run.Cursor.EntryOf(slot.Ordinal);
        tally.EntryPosition = position;
        tally.EntryCount = entries.Count;
        foreach (var entryIndex in BusScheduler.Order(run.Mode, entries.Count, position, run.Random))
        {
            if (tally.Failed || run.Offline || !run.Context.HasOperationsLeft) break;
            var moved = tally.Moved;
            if (RunVisit(slot, MatchingKeys(entries[entryIndex]), run, tally) is { Count: > 0 } keys)
                cut.Add((entryIndex, keys));
            if (tally.Moved > moved) tally.LastWorkedEntry = entryIndex;
        }

        return cut;

        IEnumerable<ItemKey> MatchingKeys(PartitionRule rule)
        {
            foreach (var key in CandidateKeys(rule, run.Stock))
            {
                if (run.Stock.UnitsOf(key) <= 0 || handled.Contains(key)) continue;
                if (rule.Evaluate(tally.Attributes(slot, key)) != PartitionMatch.Match || !slot.Filter.Admits(key)) continue;
                handled.Add(key);
                yield return key;
            }
        }
    }

    private static List<ItemKey> RunVisit(ExportSlotInput slot, IEnumerable<ItemKey> keys, RunState run, SlotTally tally)
    {
        var movedById = new Dictionary<string, long>(StringComparer.Ordinal);
        var cut = new List<ItemKey>();
        foreach (var key in keys)
        {
            if (tally.Failed || run.Offline || !run.Context.HasOperationsLeft) break;
            movedById.TryGetValue(key.Identifier, out var moved);
            var step = Send(slot, key, run, tally, moved, wholeRoot: false);
            movedById[key.Identifier] = moved + step.Units;
            if (step.ChunkCut) cut.Add(key);
        }

        // Only fall back to an oversized root when no variant of the item id moved inside the chunk.
        var retry = new List<ItemKey>();
        foreach (var key in cut)
        {
            if (tally.Failed || run.Offline || !run.Context.HasOperationsLeft) break;
            if (movedById[key.Identifier] == 0)
            {
                var step = Send(slot, key, run, tally, 0, wholeRoot: true);
                movedById[key.Identifier] = step.Units;
                if (!step.ChunkCut) continue;
            }

            retry.Add(key);
        }

        // A fresh visit may have more allowance even when the previous one underfilled its chunk.
        return retry.Where(key => movedById[key.Identifier] > 0 && run.Stock.UnitsOf(key) > 0).ToList();
    }

    private static (long Units, bool ChunkCut) Send(ExportSlotInput slot, ItemKey key, RunState run, SlotTally tally,
        long movedThisVisit, bool wholeRoot)
    {
        var policy = tally.Policy(slot, key, tally.Attributes(slot, key));
        long target = 0;
        if (policy.ReadsTarget)
        {
            if (run.TargetUnits(slot.Ordinal, key.Identifier) is not { } units)
            {
                tally.Failed = true;
                return default;
            }

            target = units;
        }

        var restocking = run.Latch.IsRestocking(slot.Ordinal, key.Identifier);
        var plan = QuantityPlanner.Plan(policy.WithoutChunk(), run.Stock.UnitsOfId(key.Identifier), target, restocking);
        if (policy.ReadsTarget) run.Latch.Set(slot.Ordinal, key.Identifier, plan.Restocking);
        switch (plan.Stop)
        {
            case QuantityStop.Blocked:
                tally.Blocked = true;
                return default;
            case QuantityStop.SourceFloor:
                return default;
            case QuantityStop.TargetLevel:
                tally.AtLevel = true;
                return default;
        }

        var hard = Math.Min(run.Stock.UnitsOf(key), plan.Allowed);
        if (hard <= 0) return default;
        var allowed = !wholeRoot && policy.TransferChunk is { } chunk ? Math.Min(hard, Math.Max(0, chunk - movedThisVisit)) : hard;
        var step = allowed > 0
            ? run.Transfer(slot.Ordinal, key, wholeRoot ? 1 : run.Context.OperationsRemaining, allowed)
            : new ExportStep(0, 0, ExportStop.LimitReached);
        var stoppedAtLimit = step.Stop is ExportStop.None or ExportStop.LimitReached;
        var chunkCut = stoppedAtLimit && (wholeRoot ? step.Units > 0 && hard > step.Units : hard > allowed);
        if (QuantityPlanner.IsFilled(policy, target + step.Units))
        {
            run.Latch.Set(slot.Ordinal, key.Identifier, false);
            tally.AtLevel = true;
        }

        if (!chunkCut && step.Units == 0 && step.Stop == ExportStop.LimitReached) tally.AtLevel = true;
        Account(key, step, run, tally);
        return (step.Units, chunkCut);
    }

    private static void Account(ItemKey key, ExportStep step, RunState run, SlotTally tally)
    {
        if (step.Pieces > 0 || step.Units > 0)
        {
            run.Context.ReduceOperations(step.Pieces);
            run.Stock.Take(key, step.Units);
            tally.Moved += step.Units;
        }

        tally.Stuck += step.StuckUnits;
        switch (step.Stop)
        {
            case ExportStop.Room:
                tally.Full = true;
                break;
            case ExportStop.Failed:
                tally.Failed = true;
                break;
            case ExportStop.Offline:
                run.Offline = true;
                break;
        }
    }

    private static IReadOnlyList<ItemKey> CandidateKeys(PartitionRule rule, ExportStock stock)
    {
        // All conditions must hold. Only a positive item condition restricts the rule to one identifier.
        foreach (var condition in rule.Conditions)
            if (condition.FieldId == PartitionFieldRegistry.Item && condition.Operator == PartitionOperator.Is &&
                condition.Target?.Text is { } identifier)
                return stock.KeysWithId(identifier);
        return stock.AllKeys;
    }

    private sealed class RunState
    {
        internal RunState(BusSchedulingMode mode, BusScheduleCursor cursor, Random random, BusTransferContext context,
            ExportStock stock, RestockLatch latch, Func<int, string, long?> targetUnits, Func<int, ItemKey, int, long, ExportStep> transfer)
        {
            Mode = mode;
            Cursor = cursor;
            Random = random;
            Context = context;
            Stock = stock;
            Latch = latch;
            TargetUnits = targetUnits;
            Transfer = transfer;
        }

        internal BusSchedulingMode Mode { get; }
        internal BusScheduleCursor Cursor { get; }
        internal Random Random { get; }
        internal BusTransferContext Context { get; }
        internal ExportStock Stock { get; }
        internal RestockLatch Latch { get; }
        internal Func<int, string, long?> TargetUnits { get; }
        internal Func<int, ItemKey, int, long, ExportStep> Transfer { get; }
        internal bool Offline { get; set; }
    }

    private sealed class SlotTally
    {
        private readonly Dictionary<ItemKey, ItemAttributeSet> _attributes = new();
        private readonly Dictionary<ItemKey, BusQuantityPolicy> _policies = new();

        internal long Moved { get; set; }
        internal int EntryPosition { get; set; }
        internal int EntryCount { get; set; }
        internal int LastWorkedEntry { get; set; } = -1;
        internal long Stuck { get; set; }
        internal bool Full { get; set; }
        internal bool Failed { get; set; }
        internal bool Blocked { get; set; }
        internal bool AtLevel { get; set; }

        internal ItemAttributeSet Attributes(ExportSlotInput slot, ItemKey key)
        {
            if (!_attributes.TryGetValue(key, out var read)) _attributes[key] = read = slot.Attributes.Read(key);
            return read;
        }

        internal BusQuantityPolicy Policy(ExportSlotInput slot, ItemKey key, ItemAttributeSet read)
        {
            if (!_policies.TryGetValue(key, out var policy))
                _policies[key] = policy = BusQuantityPolicy.ForItem(slot.Filter.ItemRules, read, slot.Policies);
            return policy;
        }

        internal BusRunResult Result(BusTransferContext context, bool offline)
        {
            // A reached destination limit waits for inventory changes. A full target waits for room.
            var wait = Failed ? BusWait.Fault
                : offline ? BusWait.Items
                : !context.HasOperationsLeft ? BusWait.None
                : Full ? BusWait.Room
                : Blocked && Moved == 0 && !AtLevel ? BusWait.None
                : BusWait.Items;
            var reason = wait == BusWait.Fault ? FailedReason
                : Full ? (wait == BusWait.Room ? RoomReason : null)
                : AtLevel && wait == BusWait.Items && !offline ? QuantityPlanner.TargetLevelReason
                : Blocked ? QuantityPlanner.BlockedReason
                : null;
            return new BusRunResult((int)Math.Min(int.MaxValue, Moved), (int)Math.Min(int.MaxValue, Stuck), reason, wait);
        }
    }
}
