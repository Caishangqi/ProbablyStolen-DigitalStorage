using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Watches target grids for added items. Each grid gets one saved delegate however many bus slots link to it, so the
/// delegate can always be removed again; the callback only marks the slots dirty, because moving items while the
/// native insertion is still running would change the grid under it.
/// </summary>
internal sealed class BusTargetSubscriptions
{
    private readonly Action<GameItem, int> _markDirty;
    private readonly Dictionary<GameInventory, Watch> _grids = new();
    private readonly Dictionary<(GameItem Bus, int Slot), GameInventory> _slots = new();

    internal BusTargetSubscriptions(Action<GameItem, int> markDirty) =>
        _markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));

    /// <summary>Watches a grid for one bus slot, moving the slot's watch when it now links elsewhere.</summary>
    internal void Ensure(GameInventory grid, GameItem bus, int slot)
    {
        if (grid == null) throw new ArgumentNullException(nameof(grid));
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        var owner = (bus, slot);
        if (_slots.TryGetValue(owner, out var current))
        {
            if (ReferenceEquals(current, grid)) return;
            Release(bus, slot);
        }

        if (!_grids.TryGetValue(grid, out var watch))
        {
            watch = new Watch(grid, this);
            _grids.Add(grid, watch);
            grid.onSlotAddItemEndFunc += watch.Handler;
        }

        watch.Owners.Add(owner);
        _slots[owner] = grid;
    }

    /// <summary>Stops watching for one bus slot; the grid's delegate goes when no slot needs it.</summary>
    internal void Release(GameItem bus, int slot)
    {
        var owner = (bus, slot);
        if (!_slots.TryGetValue(owner, out var grid)) return;
        _slots.Remove(owner);
        if (!_grids.TryGetValue(grid, out var watch)) return;
        watch.Owners.Remove(owner);
        if (watch.Owners.Count > 0) return;
        grid.onSlotAddItemEndFunc -= watch.Handler;
        _grids.Remove(grid);
    }

    /// <summary>Stops watching for every slot of a bus.</summary>
    internal void ReleaseBus(GameItem bus)
    {
        foreach (var owner in _slots.Keys.Where(owner => ReferenceEquals(owner.Bus, bus)).ToList()) Release(owner.Bus, owner.Slot);
    }

    /// <summary>Removes every delegate, as before a save loads.</summary>
    internal void Clear()
    {
        foreach (var watch in _grids.Values) watch.Grid.onSlotAddItemEndFunc -= watch.Handler;
        _grids.Clear();
        _slots.Clear();
    }

    private sealed class Watch
    {
        internal Watch(GameInventory grid, BusTargetSubscriptions owner)
        {
            Grid = grid;
            Handler = (_, _, _) =>
            {
                foreach (var (bus, slot) in Owners.ToArray()) owner._markDirty(bus, slot);
            };
        }

        internal GameInventory Grid { get; }

        internal HashSet<(GameItem Bus, int Slot)> Owners { get; } = new();

        internal Action<GameItem, GameInventory, SlotMarker> Handler { get; }
    }
}
