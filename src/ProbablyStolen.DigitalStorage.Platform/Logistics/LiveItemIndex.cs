using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Finds items by unique id. Items restored from a save or linked to a bus are already known. The store is searched only
/// for an id that no placed item has, and not again until <see cref="AllowRescan"/>.
/// </summary>
internal sealed class LiveItemIndex
{
    private readonly Dictionary<int, WeakReference<GameItem>> _items = new();
    private readonly Func<IEnumerable<GameItem?>>[] _scans;
    private int _nextScan;

    internal LiveItemIndex(params Func<IEnumerable<GameItem?>>[] scans) =>
        _scans = scans ?? throw new ArgumentNullException(nameof(scans));

    internal int ScanCount { get; private set; }

    internal long ScanTicks { get; private set; }

    /// <summary>Forgets every item before a save loads or a new game starts.</summary>
    internal void Clear()
    {
        _items.Clear();
        AllowRescan();
    }

    /// <summary>Allows another search after an event that may bring back a missing item.</summary>
    internal void AllowRescan() => _nextScan = 0;

    /// <summary>
    /// Remembers an item. Another item with the same id, such as a copy made by a mod, does not replace one that is still
    /// placed.
    /// </summary>
    internal void Register(GameItem? item)
    {
        if (item == null || item.uniqueId <= 0) return;
        if (Get(item.uniqueId) is { } known && (ReferenceEquals(known, item) || IsPlaced(known))) return;
        _items[item.uniqueId] = new WeakReference<GameItem>(item);
    }

    /// <summary>Finds an item, preferring a placed one over one that is being carried or was taken out.</summary>
    internal bool TryFind(int uniqueId, out GameItem? item)
    {
        item = Get(uniqueId);
        while ((item == null || !IsPlaced(item)) && _nextScan < _scans.Length)
        {
            Scan(_scans[_nextScan++]);
            item = Get(uniqueId);
        }

        return item != null;
    }

    private void Scan(Func<IEnumerable<GameItem?>> scan)
    {
        var started = Stopwatch.GetTimestamp();
        ScanCount++;
        try
        {
            foreach (var item in scan()) Register(item);
        }
        finally
        {
            ScanTicks += Stopwatch.GetTimestamp() - started;
        }
    }

    private GameItem? Get(int uniqueId) =>
        _items.TryGetValue(uniqueId, out var weak) && weak.TryGetTarget(out var item) &&
        item.uniqueId == uniqueId && LiveInventoryRegistry.IsItemAlive(item) ? item : null;

    // Items inside a carried container still have a parent, so the outermost item decides.
    private static bool IsPlaced(GameItem item)
    {
        for (var current = item; ;)
        {
            if (current.parentInventory is not { } inventory) return false;
            if (inventory.GetParentItem() is not { } owner) return true;
            current = owner;
        }
    }
}
