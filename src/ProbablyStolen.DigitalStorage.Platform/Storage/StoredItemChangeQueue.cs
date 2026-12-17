using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// The stored roots reported changed and not checked yet, per cell. A cell is taken out whole before it is checked, so
/// a report that arrives while the cell is checked waits for the next check instead of being cleared with it.
/// </summary>
internal sealed class StoredItemChangeQueue
{
    private Dictionary<GameItem, HashSet<GameItem>> _cells = new(ReferenceEquality<GameItem>.Instance);

    internal void Mark(GameItem cell, GameItem root)
    {
        if (!_cells.TryGetValue(cell, out var roots))
            _cells[cell] = roots = new HashSet<GameItem>(ReferenceEquality<GameItem>.Instance);
        roots.Add(root);
    }

    /// <summary>Takes the pending roots of one cell, or null when it has none.</summary>
    internal IReadOnlyCollection<GameItem>? Take(GameItem cell)
    {
        if (!_cells.TryGetValue(cell, out var roots)) return null;
        _cells.Remove(cell);
        return roots;
    }

    /// <summary>Takes the pending roots of every cell.</summary>
    internal IReadOnlyCollection<KeyValuePair<GameItem, HashSet<GameItem>>> TakeAll()
    {
        if (_cells.Count == 0) return Array.Empty<KeyValuePair<GameItem, HashSet<GameItem>>>();
        var taken = _cells;
        _cells = new Dictionary<GameItem, HashSet<GameItem>>(ReferenceEquality<GameItem>.Instance);
        return taken;
    }

    internal void Clear() => _cells.Clear();
}
