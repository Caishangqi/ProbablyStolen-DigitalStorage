using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>Why one transfer of an export run stopped.</summary>
public enum ExportStop
{
    /// <summary>The transfer moved what it was asked to.</summary>
    None,

    /// <summary>The network has no more of the key.</summary>
    SourceEmpty,

    /// <summary>What is left of the item id is what the slot keeps in the network.</summary>
    KeepReached,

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
    public ExportSlotInput(int ordinal, BusFilter filter, int keep, IItemAttributeSource attributes)
    {
        if (ordinal < 0) throw new ArgumentOutOfRangeException(nameof(ordinal));
        if (keep < 0) throw new ArgumentOutOfRangeException(nameof(keep));
        Ordinal = ordinal;
        Filter = filter ?? throw new ArgumentNullException(nameof(filter));
        Keep = keep;
        Attributes = attributes ?? throw new ArgumentNullException(nameof(attributes));
    }

    /// <summary>Gets the slot ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the slot's whole filter, which every key must also pass.</summary>
    public BusFilter Filter { get; }

    /// <summary>Gets the units of each item id the slot leaves in the network.</summary>
    public int Keep { get; }

    /// <summary>Gets the attribute source the slot's rules read.</summary>
    public IItemAttributeSource Attributes { get; }
}

/// <summary>What one export run did.</summary>
public sealed class ExportBusRun
{
    /// <summary>Creates a run result.</summary>
    public ExportBusRun(IReadOnlyDictionary<int, BusRunResult> results, bool didWork, bool budgetSpent)
    {
        Results = results;
        DidWork = didWork;
        BudgetSpent = budgetSpent;
    }

    /// <summary>Gets the result of each slot the run reached.</summary>
    public IReadOnlyDictionary<int, BusRunResult> Results { get; }

    /// <summary>Gets whether anything moved.</summary>
    public bool DidWork { get; }

    /// <summary>Gets whether the run stopped because its budget ran out, so more may be waiting.</summary>
    public bool BudgetSpent { get; }
}

/// <summary>
/// One run of an export bus, without touching native objects. Slots are visited in scheduling order and, inside a
/// slot, its list entries too: item rules in list order, then global rules. Each entry sends the network's keys it
/// matches until the network runs out of them, the slot's keep is reached, the target is full or the run's budget is
/// spent.
/// </summary>
public static class ExportBusWork
{
    /// <summary>The localization key of a slot whose move could not be confirmed.</summary>
    public const string FailedReason = "bus_run_failed";

    /// <summary>The localization key of a slot whose target had no room.</summary>
    public const string RoomReason = "bus_export_target_full";

    /// <summary>Runs the slots.</summary>
    /// <param name="slots">The usable slots in ordinal order.</param>
    /// <param name="mode">The bus's scheduling mode.</param>
    /// <param name="cursor">Where a round-robin run starts; moved on after the run.</param>
    /// <param name="random">Picks the start of a random run.</param>
    /// <param name="context">The run's budget of root items.</param>
    /// <param name="stock">The network's units, booked as the run moves them.</param>
    /// <param name="transfer">
    /// Moves up to the given root items and units of a key into a slot's target and reports what left the network.
    /// </param>
    public static ExportBusRun Run(IReadOnlyList<ExportSlotInput> slots, BusSchedulingMode mode, BusScheduleCursor cursor,
        Random random, BusTransferContext context, ExportStock stock, Func<int, ItemKey, int, long, ExportStep> transfer)
    {
        if (slots == null) throw new ArgumentNullException(nameof(slots));
        if (cursor == null) throw new ArgumentNullException(nameof(cursor));
        if (random == null) throw new ArgumentNullException(nameof(random));
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (stock == null) throw new ArgumentNullException(nameof(stock));
        if (transfer == null) throw new ArgumentNullException(nameof(transfer));

        var results = new Dictionary<int, BusRunResult>();
        var visitedSlots = 0;
        var offline = false;
        foreach (var index in BusScheduler.Order(mode, slots.Count, cursor.Slot, random))
        {
            if (offline || !context.HasOperationsLeft) break;
            visitedSlots++;
            var slot = slots[index];
            results[slot.Ordinal] = RunSlot(slot, mode, cursor, random, context, stock, transfer, out offline);
        }

        cursor.Slot = BusScheduler.Advance(mode, cursor.Slot, visitedSlots, slots.Count, context.HasDoneWork);
        return new ExportBusRun(results, context.HasDoneWork, context.HasDoneWork && !context.HasOperationsLeft);
    }

    private static BusRunResult RunSlot(ExportSlotInput slot, BusSchedulingMode mode, BusScheduleCursor cursor, Random random,
        BusTransferContext context, ExportStock stock, Func<int, ItemKey, int, long, ExportStep> transfer, out bool offline)
    {
        offline = false;
        var entries = new List<PartitionRule>(slot.Filter.ItemRules.Count + slot.Filter.GlobalRules.Count);
        entries.AddRange(slot.Filter.ItemRules);
        entries.AddRange(slot.Filter.GlobalRules);
        var handled = new HashSet<ItemKey>();
        var attributes = new Dictionary<ItemKey, ItemAttributeSet>();
        long moved = 0;
        long stuck = 0;
        var full = false;
        var failed = false;
        var visited = 0;
        var position = cursor.EntryOf(slot.Ordinal);
        foreach (var entryIndex in BusScheduler.Order(mode, entries.Count, position, random))
        {
            if (failed || offline || !context.HasOperationsLeft) break;
            visited++;
            var rule = entries[entryIndex];
            foreach (var key in CandidateKeys(rule, stock))
            {
                if (!context.HasOperationsLeft) break;
                if (stock.UnitsOf(key) <= 0 || handled.Contains(key)) continue;
                if (!attributes.TryGetValue(key, out var read)) attributes[key] = read = slot.Attributes.Read(key);
                if (rule.Evaluate(read) != PartitionMatch.Match || !slot.Filter.Admits(key)) continue;
                handled.Add(key);
                var allowed = Math.Min(stock.UnitsOf(key), stock.UnitsOfId(key.Identifier) - slot.Keep);
                if (allowed <= 0) continue;

                var step = transfer(slot.Ordinal, key, context.OperationsRemaining, allowed);
                if (step.Pieces > 0 || step.Units > 0)
                {
                    context.ReduceOperations(step.Pieces);
                    stock.Take(key, step.Units);
                    moved += step.Units;
                }
                stuck += step.StuckUnits;
                if (step.Stop == ExportStop.Room) full = true;
                else if (step.Stop == ExportStop.Failed) failed = true;
                else if (step.Stop == ExportStop.Offline) offline = true;
                if (failed || offline) break;
            }
        }

        cursor.SetEntry(slot.Ordinal, BusScheduler.Advance(mode, position, visited, entries.Count, moved > 0));
        var wait = failed ? BusWait.Fault
            : offline ? BusWait.Items
            : !context.HasOperationsLeft ? BusWait.None
            : full ? BusWait.Room : BusWait.Items;
        var reason = wait == BusWait.Fault ? FailedReason : wait == BusWait.Room ? RoomReason : null;
        return new BusRunResult((int)Math.Min(int.MaxValue, moved), (int)Math.Min(int.MaxValue, stuck), reason, wait);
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
}
