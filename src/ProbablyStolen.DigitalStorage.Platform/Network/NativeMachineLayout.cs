using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

/// <summary>Index of the occupied cells of network machines in one native inventory.</summary>
internal sealed class NativeMachineLayout
{
    private readonly GameGridInventory _grid;
    private readonly HashSet<GameItem> _dirty = new();
    private readonly HashSet<GameItem> _unsupported = new();
    private readonly Dictionary<GameItem, List<(int X, int Y, byte Kind)>> _placements = new();
    private readonly Dictionary<(int X, int Y, byte Kind), HashSet<GameItem>> _cells = new();

    internal NativeMachineLayout(GameGridInventory grid) => _grid = grid;

    internal void MarkPlaced(GameItem item) => _dirty.Add(item);

    internal void Remove(GameItem item)
    {
        _dirty.Remove(item);
        RemoveCells(item);
    }

    private void RemoveCells(GameItem item)
    {
        _unsupported.Remove(item);
        if (!_placements.TryGetValue(item, out var cells)) return;
        _placements.Remove(item);
        foreach (var cell in cells)
        {
            var items = _cells[cell];
            items.Remove(item);
            if (items.Count == 0) _cells.Remove(cell);
        }
    }

    internal bool Prepare(GameItem focus)
    {
        foreach (var item in _dirty)
        {
            RemoveCells(item);
            if (!ReferenceEquals(item.parentInventory, _grid)) continue;
            var shape = item.modifiedShape;
            // A nonzero outside cell can make the native intersection extend past the item's bounds.
            if (shape.GetOutsideBounds() != 0)
            {
                _unsupported.Add(item);
                continue;
            }

            var cells = new List<(int, int, byte)>();
            for (var y = shape.minY; y <= shape.maxY; y++)
            {
                for (var x = shape.minX; x <= shape.maxX; x++)
                {
                    var kind = shape.Get(x, y);
                    if (kind == 0) continue;
                    var cell = (x, y, kind);
                    cells.Add(cell);
                    if (!_cells.TryGetValue(cell, out var items)) _cells[cell] = items = new HashSet<GameItem>();
                    items.Add(item);
                }
            }
            _placements.Add(item, cells);
        }
        _dirty.Clear();
        return _unsupported.Count == 0 && _placements.ContainsKey(focus);
    }

    internal IEnumerable<GameItem> Neighbors(GameItem item)
    {
        var neighbors = new HashSet<GameItem>();
        foreach (var cell in _placements[item])
        {
            AddNeighbors((cell.X - 1, cell.Y, cell.Kind), neighbors);
            AddNeighbors((cell.X + 1, cell.Y, cell.Kind), neighbors);
            AddNeighbors((cell.X, cell.Y - 1, cell.Kind), neighbors);
            AddNeighbors((cell.X, cell.Y + 1, cell.Kind), neighbors);
        }

        neighbors.Remove(item);
        return neighbors;
    }

    private void AddNeighbors((int X, int Y, byte Kind) cell, HashSet<GameItem> neighbors)
    {
        if (!_cells.TryGetValue(cell, out var items)) return;
        foreach (var item in items)
            if (ReferenceEquals(item.parentInventory, _grid)) neighbors.Add(item);
    }
}
