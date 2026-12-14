using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Watches target grids for the callbacks bus slots react to. Each grid gets at most one saved delegate per callback
/// however many slots link to it, so the delegate can always be removed again; a callback only marks slots dirty,
/// because moving items while the native change is still running would change the grid under it.
/// </summary>
internal sealed class BusTargetSubscriptions
{
    private readonly Action<GameItem, int> _markDirty;
    private readonly BusTransferScope _scope;
    private readonly Dictionary<GameInventory, Watch> _grids = new(ReferenceEquality<GameInventory>.Instance);
    private readonly HashSet<Watch> _stackWatches = new();
    private long _stackRevision;
    private readonly Dictionary<(GameItem Bus, int Slot), GameInventory> _slots = new();

    internal BusTargetSubscriptions(Action<GameItem, int> markDirty, BusTransferScope scope)
    {
        _markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    /// <summary>Watches a grid for one bus slot, moving the slot's watch when it now links elsewhere.</summary>
    internal void Ensure(GameInventory grid, GameItem bus, int slot, BusWatchEvents events, IOBusKind kind,
        BusTargetKey? stackTarget = null)
    {
        if (grid == null) throw new ArgumentNullException(nameof(grid));
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (events == BusWatchEvents.None) throw new ArgumentOutOfRangeException(nameof(events));
        var owner = (bus, slot);
        if (_slots.TryGetValue(owner, out var current))
        {
            if (ReferenceEquals(current, grid) && _grids.TryGetValue(grid, out var same) &&
                same.Owners.TryGetValue(owner, out var watched) && watched == (events, kind, stackTarget)) return;
            Release(bus, slot);
        }

        if (!_grids.TryGetValue(grid, out var watch))
        {
            watch = new Watch(grid, this);
            _grids.Add(grid, watch);
        }

        if (stackTarget.HasValue || _stackWatches.Contains(watch)) _stackRevision++;
        watch.Owners[owner] = (events, kind, stackTarget);
        if (stackTarget.HasValue)
        {
            watch.NeedsStackBaseline = true;
            _stackWatches.Add(watch);
        }
        watch.Hook();
        _slots[owner] = grid;
    }

    /// <summary>Stops watching for one bus slot; a grid's delegates go when no slot needs them.</summary>
    internal void Release(GameItem bus, int slot)
    {
        var owner = (bus, slot);
        if (!_slots.TryGetValue(owner, out var grid)) return;
        _slots.Remove(owner);
        if (!_grids.TryGetValue(grid, out var watch)) return;
        var watchedStacks = _stackWatches.Contains(watch);
        if (watchedStacks) _stackRevision++;
        watch.Owners.Remove(owner);
        watch.Baseline?.Owners.Remove(owner);
        if (watchedStacks && !watch.Owners.Values.Any(subscription => subscription.StackTarget.HasValue))
        {
            _stackWatches.Remove(watch);
            watch.Baseline = null;
        }
        watch.Hook();
        if (watch.Owners.Count == 0) _grids.Remove(grid);
    }

    /// <summary>Stops watching for every slot of a bus.</summary>
    internal void ReleaseBus(GameItem bus)
    {
        foreach (var owner in _slots.Keys.Where(owner => ReferenceEquals(owner.Bus, bus)).ToList()) Release(owner.Bus, owner.Slot);
    }

    /// <summary>Removes every delegate, as before a save loads.</summary>
    internal void Clear()
    {
        foreach (var watch in _grids.Values)
        {
            watch.Owners.Clear();
            watch.Hook();
        }
        _grids.Clear();
        _slots.Clear();
        _stackWatches.Clear();
        _stackRevision++;
    }

    /// <summary>Gets the callbacks currently hooked on a grid, for checking that releasing leaves none behind.</summary>
    internal BusWatchEvents HookedOn(GameInventory grid) => _grids.TryGetValue(grid, out var watch) ? watch.Hooked : BusWatchEvents.None;

    internal void MarkImports(GameInventory grid)
    {
        if (_scope.Running || !_grids.TryGetValue(grid, out var watch)) return;
        foreach (var (owner, subscription) in watch.Owners)
            if (subscription.Kind == IOBusKind.Import) _markDirty(owner.Bus, owner.Slot);
    }

    internal void ResetStackBaselines()
    {
        _stackRevision++;
        foreach (var watch in _stackWatches)
        {
            watch.Baseline?.Clear();
            watch.NeedsStackBaseline = true;
        }
    }

    internal void SampleStacks(Func<GameItem, int, BusTargetKey, GameInventory, bool> eligible, bool reportChanges,
        bool initializeOnly = false, bool wakeExports = true)
    {
        if (_scope.Running || SaveManager.IsDecoding) return;
        var revision = _stackRevision;
        foreach (var watch in _stackWatches)
        {
            if (initializeOnly && !watch.NeedsStackBaseline) continue;
            var baseline = watch.Baseline ??= new StackBaseline();

            // Check all links first so a grid with no surviving managed link is never read.
            foreach (var (owner, subscription) in watch.Owners)
            {
                var active = subscription.StackTarget is { } key && eligible(owner.Bus, owner.Slot, key, watch.Grid);
                if (revision != _stackRevision)
                {
                    baseline.NextOwners.Clear();
                    return;
                }
                if (active) baseline.NextOwners.Add(owner);
            }
            watch.NeedsStackBaseline = false;
            if (baseline.NextOwners.Count == 0)
            {
                baseline.Clear();
                continue;
            }

            var (increased, decreased) = baseline.Capture(watch.Grid, reportChanges);
            if (increased || decreased)
                foreach (var owner in baseline.NextOwners)
                    if (baseline.Owners.Contains(owner) && (watch.Owners[owner].Kind == IOBusKind.Import ? increased : decreased && wakeExports))
                        _markDirty(owner.Bus, owner.Slot);
            baseline.Advance();
        }
    }

    private void Notify(Watch watch, BusWatchEvents happened)
    {
        foreach (var ((bus, slot), (events, _, _)) in watch.Owners.ToArray())
        {
            if ((events & happened) == 0 || _scope.Running) continue;
            _markDirty(bus, slot);
        }
    }

    private sealed class StackBaseline
    {
        private Dictionary<GameItem, int> _previous = new(ReferenceEquality<GameItem>.Instance);
        private Dictionary<GameItem, int> _next = new(ReferenceEquality<GameItem>.Instance);

        internal HashSet<(GameItem Bus, int Slot)> Owners { get; private set; } = new();
        internal HashSet<(GameItem Bus, int Slot)> NextOwners { get; private set; } = new();

        internal (bool Increased, bool Decreased) Capture(GameInventory grid, bool reportChanges)
        {
            var increased = false;
            var decreased = false;
            foreach (var item in grid.childItems)
            {
                if (item == null || !ReferenceEquals(item.parentInventory, grid)) continue;
                var units = item.unitCount;
                if (units <= 0) continue;
                _next[item] = units;
                if (!reportChanges || !_previous.TryGetValue(item, out var previous)) continue;
                increased |= units > previous;
                decreased |= units < previous;
            }
            return (increased, decreased);
        }

        internal void Advance()
        {
            (_previous, _next) = (_next, _previous);
            (Owners, NextOwners) = (NextOwners, Owners);
            _next.Clear();
            NextOwners.Clear();
        }

        internal void Clear()
        {
            _previous.Clear();
            _next.Clear();
            Owners.Clear();
            NextOwners.Clear();
        }
    }

    private sealed class Watch
    {
        private readonly Action<GameItem, GameInventory, SlotMarker> _added;
        private readonly Action<GameItem, GameInventory, SlotMarker> _removed;
        private readonly Action<GameItem, GameInventory, SlotMarker> _amount;

        internal Watch(GameInventory grid, BusTargetSubscriptions owner)
        {
            Grid = grid;
            _added = (_, _, _) => owner.Notify(this, BusWatchEvents.Add);
            _removed = (_, _, _) => owner.Notify(this, BusWatchEvents.RemoveEnd);
            _amount = (_, _, _) => owner.Notify(this, BusWatchEvents.ChangeAmount);
        }

        internal GameInventory Grid { get; }

        internal Dictionary<(GameItem Bus, int Slot), (BusWatchEvents Events, IOBusKind Kind, BusTargetKey? StackTarget)> Owners { get; } = new();

        internal StackBaseline? Baseline { get; set; }
        internal bool NeedsStackBaseline { get; set; }

        internal BusWatchEvents Hooked { get; private set; }

        /// <summary>Hooks exactly the callbacks the remaining owners need.</summary>
        internal void Hook()
        {
            var needed = Owners.Values.Aggregate(BusWatchEvents.None, (all, owner) => all | owner.Events);
            Toggle(needed, BusWatchEvents.Add, () => Grid.onSlotAddItemEndFunc += _added, () => Grid.onSlotAddItemEndFunc -= _added);
            Toggle(needed, BusWatchEvents.RemoveEnd, () => Grid.onSlotRemoveItemEndFunc += _removed,
                () => Grid.onSlotRemoveItemEndFunc -= _removed);
            Toggle(needed, BusWatchEvents.ChangeAmount, () => Grid.onSlotChangeAmountItemFunc += _amount,
                () => Grid.onSlotChangeAmountItemFunc -= _amount);
        }

        private void Toggle(BusWatchEvents needed, BusWatchEvents flag, Action hook, Action unhook)
        {
            var want = (needed & flag) != 0;
            var have = (Hooked & flag) != 0;
            if (want == have) return;
            if (want) hook();
            else unhook();
            Hooked = want ? Hooked | flag : Hooked & ~flag;
        }
    }
}
