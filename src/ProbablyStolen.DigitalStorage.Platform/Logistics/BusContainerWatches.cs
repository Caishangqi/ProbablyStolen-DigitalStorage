using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Watches linked liquid containers for being put down again, wherever that is. The watch outlives a lost target, so a
/// container the player carried away works again as soon as it is placed.
/// </summary>
internal sealed class BusContainerWatches
{
    private readonly Action<GameItem, int> _markDirty;
    private readonly Dictionary<GameItem, Watch> _items = new(ReferenceEquality<GameItem>.Instance);
    private readonly Dictionary<(GameItem Bus, int Slot), GameItem> _slots = new();

    internal BusContainerWatches(Action<GameItem, int> markDirty) =>
        _markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));

    internal void Ensure(GameItem container, GameItem bus, int slot)
    {
        if (_slots.TryGetValue((bus, slot), out var current))
        {
            if (ReferenceEquals(current, container)) return;
            Release(bus, slot);
        }

        if (!_items.TryGetValue(container, out var watch)) _items.Add(container, watch = new Watch(container, Notify));
        watch.Owners.Add((bus, slot));
        _slots[(bus, slot)] = container;
    }

    internal void Release(GameItem bus, int slot)
    {
        if (!_slots.Remove((bus, slot), out var container) || !_items.TryGetValue(container, out var watch)) return;
        watch.Owners.Remove((bus, slot));
        if (watch.Owners.Count != 0) return;
        watch.Unhook();
        _items.Remove(container);
    }

    internal void ReleaseBus(GameItem bus)
    {
        foreach (var owner in _slots.Keys.Where(owner => ReferenceEquals(owner.Bus, bus)).ToArray()) Release(owner.Bus, owner.Slot);
    }

    internal void Clear()
    {
        foreach (var watch in _items.Values) watch.Unhook();
        _items.Clear();
        _slots.Clear();
    }

    internal void Notify(GameItem container)
    {
        if (!_items.TryGetValue(container, out var watch)) return;
        foreach (var (bus, slot) in watch.Owners.ToArray()) _markDirty(bus, slot);
    }

    private sealed class Watch
    {
        private readonly GameItem _container;
        private readonly Action<GameItem, GameInventory, SlotMarker> _placed;

        internal Watch(GameItem container, Action<GameItem> notify)
        {
            _container = container;
            _placed = (_, _, _) => notify(container);
            container.onSlotAddItemFunc += _placed;
        }

        internal HashSet<(GameItem Bus, int Slot)> Owners { get; } = new();

        internal void Unhook() => _container.onSlotAddItemFunc -= _placed;
    }
}
