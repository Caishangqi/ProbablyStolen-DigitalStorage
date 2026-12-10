using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Api.Storage;

// Lets a read-only Compat check reuse the native owned-item scan while the platform still filters its result.
internal sealed class OwnedItemLookup
{
    [ThreadStatic] private static OwnedItemLookup? _pending;

    private readonly PlayerStore _store;
    private readonly Predicate<GameItem> _acceptsStoredType;
    private List<GameItem>? _storedCandidates;

    private OwnedItemLookup(PlayerStore store, Predicate<GameItem> acceptsStoredType)
    {
        _store = store;
        _acceptsStoredType = acceptsStoredType;
    }

    internal static bool Any(PlayerStore store, bool owned, Func<GameItem, bool> matches, Predicate<GameItem> acceptsStoredType)
    {
        if (!owned) return store.FindAllItem(false).Any(matches);
        var previous = _pending;
        var lookup = new OwnedItemLookup(store, acceptsStoredType);
        List<GameItem> visible;
        _pending = lookup;
        try
        {
            visible = store.FindAllItem(true);
        }
        finally
        {
            _pending = previous;
        }

        return visible.Any(matches) || lookup._storedCandidates?.Any(matches) == true;
    }

    internal static OwnedItemLookup? Take(PlayerStore? store, bool owned)
    {
        var lookup = _pending;
        if (!owned || lookup == null || !ReferenceEquals(store, lookup._store)) return null;
        _pending = null;
        return lookup;
    }

    internal void Collect(IReadOnlyList<GameItem> items, bool[] hidden, Predicate<GameItem> hasOwnedCell)
    {
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (!hidden[index] || !_acceptsStoredType(item) || !hasOwnedCell(item)) continue;
            (_storedCandidates ??= new List<GameItem>()).Add(item);
        }
    }
}
