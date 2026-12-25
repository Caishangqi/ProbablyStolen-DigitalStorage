using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// An import bus: each slot moves what its filter admits from its target grid or linked container into the network.
/// During the day a slot stores at most one batch per run; slots that left something behind run again when the network
/// changes.
/// </summary>
internal sealed class ImportBusPart : IOBusPart
{
    /// <summary>The most items one slot hands to storage at a time during the day, matching the native hopper batch.</summary>
    internal const int BatchSize = 64;

    private readonly GridImportStrategy _strategy;
    private readonly IFluidBusStrategy _fluids;
    private BusSchedulingMode _mode;
    private int _nextSlot;

    internal ImportBusPart(GameItem bus, BusTickManagerService service, BusConfigCache configs, GridImportStrategy strategy,
        IFluidBusStrategy fluids)
        : base(bus, IOBusDefinition.Import, service, configs)
    {
        _strategy = strategy ?? throw new ArgumentNullException(nameof(strategy));
        _fluids = fluids ?? throw new ArgumentNullException(nameof(fluids));
    }

    /// <summary>
    /// Gets the callbacks of items arriving in the target, including a stack merged into one already there, which
    /// only changes that stack's count.
    /// </summary>
    internal override BusWatchEvents WatchEvents => BusWatchEvents.Add | BusWatchEvents.ChangeAmount;

    /// <inheritdoc />
    internal override BusWorkOutcome DoBusWork(IReadOnlyList<int> slots, Func<bool> hasTime,
        IReadOnlyDictionary<int, BusCountWake>? countSources = null)
    {
        if (!TryReadWorkConfig(out _, out var tags)) return new BusWorkOutcome(false, Array.Empty<int>());
        var (count, order) = VisitOrder(slots);
        var again = new List<int>();
        var lastWorked = -1;
        var lastTried = -1;
        for (var index = 0; index < order.Count; index++)
        {
            if (!hasTime())
            {
                for (; index < order.Count; index++) again.Add(order[index]);
                Advance(count, lastTried);
                return new BusWorkOutcome(lastWorked >= 0, again);
            }

            var ordinal = order[index];
            var (moved, more) = RunSlot(ordinal, BatchSize, tags, countSources?.GetValueOrDefault(ordinal).Grid);
            if (ordinal >= 0 && ordinal < count) lastTried = ordinal;
            if (moved) lastWorked = ordinal;
            if (more) again.Add(ordinal);
            if (IsGone || !RunConfigIsCurrent(tags)) return new BusWorkOutcome(lastWorked >= 0, Array.Empty<int>());
        }

        Advance(count, lastWorked);
        return new BusWorkOutcome(lastWorked >= 0, again);
    }

    /// <inheritdoc />
    internal override bool RunNight(NightPass pass, IReadOnlyCollection<int> dirtySlots,
        IReadOnlyDictionary<int, BusCountWake>? countSources = null, long? countWakeCutoff = null)
    {
        if (!TryReadWorkConfig(out var config, out var tags)) return false;
        var connected = config.Slots.Where(slot => slot.Target.HasValue).Select(slot => slot.Ordinal).ToArray();
        var (count, order) = VisitOrder(connected);
        var lastWorked = -1;
        foreach (var ordinal in order)
        {
            // Each pass stores at least one item or stops, so the loop ends.
            bool more;
            do
            {
                var result = RunSlot(ordinal, int.MaxValue, tags);
                if (result.Moved) lastWorked = ordinal;
                if (IsGone || !RunConfigIsCurrent(tags)) return lastWorked >= 0;
                more = result.More;
            }
            while (more);
        }

        Advance(count, lastWorked);
        return lastWorked >= 0;
    }

    internal override void OnLayoutChanged()
    {
        base.OnLayoutChanged();
        _nextSlot = 0;
    }

    protected override void OnConfigRead(BusConfig config)
    {
        if (_mode == config.Scheduling) return;
        _mode = config.Scheduling;
        _nextSlot = 0;
    }

    private (int Count, IReadOnlyList<int> Order) VisitOrder(IReadOnlyList<int> slots)
    {
        if (_mode != BusSchedulingMode.RoundRobin) return (0, slots);
        var count = AvailableSlots;
        var marked = new HashSet<int>(slots);
        return (count, BusScheduler.RoundRobinOrder(count, _nextSlot).Where(marked.Remove).Concat(slots.Where(marked.Remove)).ToArray());
    }

    private void Advance(int count, int lastSlot)
    {
        if (lastSlot >= 0 && lastSlot < count)
            _nextSlot = BusScheduler.Advance(_mode, lastSlot, 1, count, didWork: true);
    }

    /// <summary>Runs again the slots whose last run left items behind; the network may take them now.</summary>
    internal override void OnNetworkChanged(BusSlotContent? content)
    {
        foreach (var (ordinal, result) in LatestResults(content))
            if (result.HasStuck) Service.MarkDirty(this, ordinal);
    }

    /// <summary>Offers a hopper overflow remainder to one slot whose target is the grid it came from.</summary>
    internal OverflowOutcome OfferOverflow(GameInventory source, DetachedOverflowRoot root, int ordinal)
    {
        var outcome = root.Observe();
        if (outcome != OverflowOutcome.PendingFallback) return outcome;
        try
        {
            if (ordinal >= AvailableSlots) return OverflowOutcome.PendingFallback;
            if (!TryReadWorkConfig(out var config, out var tags) || !config.TryGet(ordinal, out var slot) ||
                !slot.Enabled || slot.Content != BusSlotContent.Items || slot.Fault != BusSlotFault.None || !ImportBusOverflowRouter.LinksSource(slot, source,
                    key => Service.Resolver.TryResolve(key, Kind, out var target, out _) ? target : null))
                return OverflowOutcome.PendingFallback;

            // MayRemove always refuses a detached root. Inventory removal checks belong to the placed-root path.
            if (BusItemExtractionGuard.DetachedRefusal(root.Item) != null || root.Identify() is not { } itemKey ||
                !Configs.Filter(Bus, slot).Admits(itemKey)) return OverflowOutcome.PendingFallback;
            if (!IsUnlocked(ordinal) || !RunConfigIsCurrent(tags))
                return OverflowOutcome.PendingFallback;
            return _strategy.StoreOverflow(Bus, root);
        }
        catch (Exception error)
        {
            root.Record(error);
            return root.Observe();
        }
    }

    // More is true when the batch was full and stored something, so more items may be waiting.
    private (bool Moved, bool More) RunSlot(int ordinal, int limit, BusTags tags, GameInventory? countSource = null)
    {
        if (!TryResolveSlot(ordinal, out var slot, out var grid, countSource: countSource)) return (false, false);
        if (slot.Content == BusSlotContent.Fluids) return RunFluidSlot(slot, grid, tags);
        bool Links()
        {
            return IsUnlocked(ordinal) && RunConfigIsCurrent(tags) && slot.Target is { } key &&
                Service.Resolver.TryResolve(key, Kind, out var linked, out _) && ReferenceEquals(grid, linked) && RunConfigIsCurrent(tags);
        }
        var (result, more) = _strategy.Run(Bus, grid, slot, Configs.Filter(Bus, slot), QuantityPolicies, Latch,
            limit, Links);
        if (RunConfigIsCurrent(tags)) Record(ordinal, result);
        return (result.MovedUnits > 0, more);
    }

    private (bool Moved, bool More) RunFluidSlot(BusSlotConfig slot, GameInventory grid, BusTags tags)
    {
        if (Service.Resolver.FindContainer(slot.Target!.Value, grid) is not { } container)
        {
            Record(slot.Ordinal, BusRunResult.Nothing, BusSlotContent.Fluids);
            return (false, false);
        }

        using var running = Service.Scope.Enter(Kind);
        var (result, more) = _fluids.Import(Bus, slot.Ordinal, container, new BusFluidFilter(Kind, slot), QuantityPolicies, Latch,
            _ => RunConfigIsCurrent(tags) && LinksContainer(slot, container));
        if (RunConfigIsCurrent(tags)) Record(slot.Ordinal, result, BusSlotContent.Fluids);
        return (result.MovedUnits > 0, more);
    }
}
