using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// An import bus: each slot moves the items its filter admits from its target grid into the network. During the day a
/// slot hands at most one batch to storage per run; slots that left items behind run again when the network changes.
/// </summary>
internal sealed class ImportBusPart : IOBusPart
{
    /// <summary>The most items one slot hands to storage at a time during the day, matching the native hopper batch.</summary>
    internal const int BatchSize = 64;

    private readonly GridImportStrategy _strategy;

    internal ImportBusPart(GameItem bus, BusTickManagerService service, BusConfigCache configs, GridImportStrategy strategy)
        : base(bus, IOBusDefinition.Import, service, configs) =>
        _strategy = strategy ?? throw new ArgumentNullException(nameof(strategy));

    /// <summary>
    /// Gets the callbacks of items arriving in the target, including a stack merged into one already there, which
    /// only changes that stack's count.
    /// </summary>
    internal override BusWatchEvents WatchEvents => BusWatchEvents.Add | BusWatchEvents.ChangeAmount;

    /// <inheritdoc />
    internal override BusWorkOutcome DoBusWork(IReadOnlyList<int> slots, Func<bool> hasTime)
    {
        var again = new List<int>();
        var didWork = false;
        for (var index = 0; index < slots.Count; index++)
        {
            if (!hasTime())
            {
                for (; index < slots.Count; index++) again.Add(slots[index]);
                break;
            }

            var (moved, more) = RunSlot(slots[index], BatchSize);
            didWork |= moved;
            if (more) again.Add(slots[index]);
            if (IsGone) break;
        }

        return new BusWorkOutcome(didWork, again);
    }

    /// <inheritdoc />
    internal override bool RunNight(NightPass pass, IReadOnlyCollection<int> dirtySlots)
    {
        var read = ReadConfig();
        if (read.State != BusConfigState.Readable) return false;
        var moved = false;
        foreach (var slot in read.Config.Slots)
        {
            // Each pass stores at least one item or stops, so the loop ends.
            bool more;
            do
            {
                var result = RunSlot(slot.Ordinal, int.MaxValue);
                moved |= result.Moved;
                more = result.More;
            }
            while (more);
        }

        return moved;
    }

    /// <summary>Runs again the slots whose last run left items behind; the network may take them now.</summary>
    internal override void OnNetworkChanged()
    {
        foreach (var (ordinal, result) in LatestResults)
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
            var read = ReadConfig();
            if (read.State != BusConfigState.Readable || !read.Config.TryGet(ordinal, out var slot) ||
                !ImportBusOverflowRouter.LinksSource(slot, source,
                    key => Service.Resolver.TryResolve(key, out var target, out _, allowSourceInventory: true) ? target : null))
                return OverflowOutcome.PendingFallback;

            // MayRemove always refuses a detached root. Inventory removal checks belong to the placed-root path.
            if (BusItemExtractionGuard.DetachedRefusal(root.Item) != null || root.Identify() is not { } itemKey ||
                !Configs.Filter(Bus, slot).Admits(itemKey)) return OverflowOutcome.PendingFallback;
            if (!IsUnlocked(ordinal) || !ReadConfig().Config.TryGet(ordinal, out var current) || !ReferenceEquals(slot, current))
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
    private (bool Moved, bool More) RunSlot(int ordinal, int limit)
    {
        if (!TryResolveSlot(ordinal, out var slot, out var grid)) return (false, false);
        bool Links()
        {
            var read = ReadConfig();
            return !IsGone && Bus.parentInventory != null && IsUnlocked(ordinal) && read.State == BusConfigState.Readable &&
                read.Config.TryGet(ordinal, out var current) && ReferenceEquals(slot, current) && slot.Target is { } key &&
                Service.Resolver.TryResolve(key, out var linked, out _, allowSourceInventory: true) && ReferenceEquals(grid, linked);
        }
        var (result, more) = _strategy.Run(Bus, grid, slot, Configs.Filter(Bus, slot), limit, Links);
        Record(ordinal, result);
        return (result.MovedUnits > 0, more);
    }
}
