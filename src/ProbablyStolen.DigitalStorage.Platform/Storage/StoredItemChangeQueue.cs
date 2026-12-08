using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// The stored roots reported changed and not checked yet, per cell. A cell is taken out whole before it is checked, so
/// a report that arrives while the cell is checked waits for the next check instead of being cleared with it.
/// </summary>
internal sealed class StoredItemChangeQueue
{
    private Dictionary<GameItem, PendingCell> _cells = new(ReferenceEquality<GameItem>.Instance);

    /// <param name="cell">The cell.</param>
    /// <param name="root">The changed root.</param>
    /// <param name="counted">The units the contents counted for the root before its count changed, or null when the
    /// count did not change.</param>
    internal void Mark(GameItem cell, GameItem root, CountedUnits? counted)
    {
        if (!_cells.TryGetValue(cell, out var pending)) _cells[cell] = pending = new PendingCell(cell);
        pending.Add(root, counted);
    }

    /// <summary>Takes the pending roots of one cell, or null when it has none.</summary>
    internal PendingCell? Take(GameItem cell)
    {
        if (!_cells.TryGetValue(cell, out var pending)) return null;
        _cells.Remove(cell);
        return pending;
    }

    /// <summary>Takes the pending roots of every cell.</summary>
    internal IReadOnlyCollection<PendingCell> TakeAll()
    {
        if (_cells.Count == 0) return System.Array.Empty<PendingCell>();
        var taken = _cells.Values;
        _cells = new Dictionary<GameItem, PendingCell>(ReferenceEquality<GameItem>.Instance);
        return taken;
    }

    internal void Clear() => _cells.Clear();
}

/// <summary>
/// The changed roots of one cell, each with the units its cell's contents counted for it: the count before the first
/// change since the last check.
/// </summary>
internal sealed class PendingCell
{
    private readonly Dictionary<GameItem, CountedUnits?> _roots = new(ReferenceEquality<GameItem>.Instance);

    internal PendingCell(GameItem cell) => Cell = cell;

    internal GameItem Cell { get; }

    internal IReadOnlyDictionary<GameItem, CountedUnits?> Roots => _roots;

    internal void Add(GameItem root, CountedUnits? counted)
    {
        if (_roots.TryGetValue(root, out var first) && first != null) return;
        _roots[root] = counted;
    }
}

/// <summary>
/// The units a cell's contents counted for a root, with the contents' usage as it was then. The count is what the
/// contents still hold for the root only while that usage is unchanged: a move this mod accounted for in between used
/// the root's live count.
/// </summary>
internal readonly struct CountedUnits
{
    /// <param name="units">The counted units.</param>
    /// <param name="usage">The usage of the cell's loaded contents, or null when the cell was not loaded.</param>
    internal CountedUnits(int units, CellUsage? usage)
    {
        Units = units;
        Usage = usage;
        Revision = usage?.Revision ?? 0;
    }

    internal int Units { get; }

    internal CellUsage? Usage { get; }

    internal long Revision { get; }
}
