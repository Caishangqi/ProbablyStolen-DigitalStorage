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
    private readonly Action<GameItem, int, GameInventory?> _markDirty;
    private readonly BusTransferScope _scope;
    private readonly BusContainerWatches _containers;
    private readonly int _mainThread = Environment.CurrentManagedThreadId;
    private readonly Dictionary<GameInventory, Watch> _grids = new(ReferenceEquality<GameInventory>.Instance);
    private readonly Dictionary<(GameItem Bus, int Slot), GameInventory> _slots = new();
    private readonly Dictionary<(GameItem Bus, int Slot), GameInventory[]> _contents = new();

    internal BusTargetSubscriptions(Action<GameItem, int, GameInventory?> markDirty, BusTransferScope scope)
    {
        _markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _containers = new BusContainerWatches((bus, slot) =>
        {
            if (!_scope.Running) _markDirty(bus, slot, null);
        });
    }

    /// <summary>Watches a grid for one bus slot, moving the slot's watch when it now links elsewhere.</summary>
    internal void Ensure(GameInventory grid, GameItem bus, int slot, BusWatchEvents events, IOBusKind kind)
    {
        if (grid == null) throw new ArgumentNullException(nameof(grid));
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (events == BusWatchEvents.None) throw new ArgumentOutOfRangeException(nameof(events));
        _containers.Release(bus, slot);
        var owner = (bus, slot);
        if (_slots.TryGetValue(owner, out var current))
        {
            if (ReferenceEquals(current, grid) && _grids.TryGetValue(grid, out var same) &&
                same.Owners.TryGetValue(owner, out var watched) && watched == (events, kind)) return;
            Release(bus, slot);
        }

        AddOwner(grid, owner, events, kind);
        _slots[owner] = grid;
    }

    /// <summary>A container that fills up in place raises no callback on the grid it lies in.</summary>
    internal void EnsureContents(GameItem bus, int slot, IReadOnlyCollection<GameInventory> grids, BusWatchEvents events, IOBusKind kind)
    {
        var owner = (bus, slot);
        if (!_slots.TryGetValue(owner, out var linked)) return;
        _contents.TryGetValue(owner, out var previous);
        if (previous == null && grids.Count == 0) return;
        var wanted = grids.Where(grid => !ReferenceEquals(grid, linked)).ToArray();
        if (previous != null)
            foreach (var grid in previous.Where(grid => !wanted.Any(other => ReferenceEquals(other, grid)))) RemoveOwner(grid, owner);
        foreach (var grid in wanted) AddOwner(grid, owner, events, kind);
        if (wanted.Length == 0) _contents.Remove(owner);
        else _contents[owner] = wanted;
    }

    private void AddOwner(GameInventory grid, (GameItem Bus, int Slot) owner, BusWatchEvents events, IOBusKind kind)
    {
        if (!_grids.TryGetValue(grid, out var watch))
        {
            watch = new Watch(grid, this);
            _grids.Add(grid, watch);
        }

        watch.Owners[owner] = (events, kind);
        watch.Hook();
    }

    private void RemoveOwner(GameInventory grid, (GameItem Bus, int Slot) owner)
    {
        if (!_grids.TryGetValue(grid, out var watch)) return;
        watch.Owners.Remove(owner);
        watch.Hook();
        if (watch.Owners.Count == 0) _grids.Remove(grid);
    }

    /// <summary>Watches a linked liquid container for one bus slot instead of a grid.</summary>
    internal void EnsureContainer(GameItem container, GameItem bus, int slot)
    {
        ReleaseGrid(bus, slot);
        _containers.Ensure(container, bus, slot);
    }

    /// <summary>Stops watching for one bus slot; a grid's delegates go when no slot needs them.</summary>
    internal void Release(GameItem bus, int slot)
    {
        _containers.Release(bus, slot);
        ReleaseGrid(bus, slot);
    }

    private void ReleaseGrid(GameItem bus, int slot)
    {
        var owner = (bus, slot);
        if (!_slots.TryGetValue(owner, out var grid)) return;
        _slots.Remove(owner);
        RemoveOwner(grid, owner);
        if (!_contents.TryGetValue(owner, out var contents)) return;
        _contents.Remove(owner);
        foreach (var inner in contents) RemoveOwner(inner, owner);
    }

    /// <summary>Stops watching for every slot of a bus.</summary>
    internal void ReleaseBus(GameItem bus)
    {
        _containers.ReleaseBus(bus);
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
        _contents.Clear();
        _containers.Clear();
    }

    /// <summary>Marks the fluid slots linked to a container or to the slot it sits in.</summary>
    internal void NotifyFluidChanged(GameItem container)
    {
        if (_scope.Running) return;
        _containers.Notify(container);
        if (container.parentInventory is not { } grid || !_grids.TryGetValue(grid, out var watch)) return;
        foreach (var (owner, subscription) in watch.Owners)
            if ((subscription.Events & BusWatchEvents.Fluids) != 0) _markDirty(owner.Bus, owner.Slot, null);
    }

    internal void MarkImports(GameInventory grid)
    {
        if (_scope.Running || !_grids.TryGetValue(grid, out var watch)) return;
        foreach (var (owner, subscription) in watch.Owners)
            if (subscription.Kind == IOBusKind.Import && (subscription.Events & BusWatchEvents.Fluids) == 0) _markDirty(owner.Bus, owner.Slot, null);
    }

    internal IOBusHooks.UnitCountChange CaptureUnitCount(GameItem item) => LiveRootWatch(item) is { } watch
        ? new IOBusHooks.UnitCountChange(watch, item.unitCount)
        : default;

    internal void NotifyUnitCountChanged(GameItem item, IOBusHooks.UnitCountChange before)
    {
        if (before.Target is not { } watch || Environment.CurrentManagedThreadId != _mainThread || item.unitCount == before.Units ||
            !ReferenceEquals(item.parentInventory, watch.Grid) || !ReferenceEquals(LiveRootWatch(item), watch)) return;

        var kind = item.unitCount > before.Units ? IOBusKind.Import : IOBusKind.Export;
        foreach (var (owner, subscription) in watch.Owners)
            if (subscription.Kind == kind && (subscription.Events & BusWatchEvents.Fluids) == 0)
                _markDirty(owner.Bus, owner.Slot, _slots.TryGetValue(owner, out var linked) && ReferenceEquals(linked, watch.Grid) ? watch.Grid : null);
    }

    private Watch? LiveRootWatch(GameItem item) =>
        Environment.CurrentManagedThreadId == _mainThread && !_scope.Running && !SaveManager.IsDecoding &&
        item.parentInventory is { } grid &&
        _grids.TryGetValue(grid, out var watch) && LiveInventoryRegistry.IsItemAlive(item) && LiveInventoryRegistry.IsAlive(grid) &&
        grid.childItems.Any(root => ReferenceEquals(root, item)) ? watch : null;

    private void Notify(Watch watch, BusWatchEvents happened)
    {
        foreach (var ((bus, slot), (events, _)) in watch.Owners.ToArray())
        {
            if ((events & happened) == 0 || _scope.Running) continue;
            _markDirty(bus, slot, null);
        }
    }

    internal sealed class Watch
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

        internal Dictionary<(GameItem Bus, int Slot), (BusWatchEvents Events, IOBusKind Kind)> Owners { get; } = new();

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
