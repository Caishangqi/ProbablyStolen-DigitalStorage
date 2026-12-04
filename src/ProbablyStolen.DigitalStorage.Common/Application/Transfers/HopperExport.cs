using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>One intake's position in priority, page and slot order. No native items survive between batches.</summary>
internal sealed class HopperExport
{
    internal const int MaxPages = 4;
    internal const int MaxAttempts = 8;
    private int _cell;
    private int _page;
    private int _lastX = -1;
    private int _lastY = -1;

    internal bool HasMore { get; private set; }

    internal long Move<T>(IReadOnlyList<(T Cell, BasicCellInventory Inventory)> cells,
        Func<T, CellView, int, IRootSource> readPage, Func<string, bool> matches, int keep,
        Func<long, IRootSink> destination, IActionSource source)
    {
        if (_cell >= cells.Count) Reset();
        var pages = 0;
        var attempts = 0;
        long moved = 0;
        while (_cell < cells.Count && pages < MaxPages)
        {
            var (cell, inventory) = cells[_cell];
            var view = inventory.View;
            pages++;
            if (_page < view.Pages.Count && !view.Pages[_page].IsEmpty && !view.Pages[_page].IsProtected)
            {
                var stored = readPage(cell, view, _page);
                foreach (var root in stored.Snapshot())
                {
                    if (root.Y < _lastY || root.Y == _lastY && root.X <= _lastX) continue;
                    // A refused or partially moved root also advances the cursor.
                    if (attempts == MaxAttempts)
                    {
                        HasMore = true;
                        return moved;
                    }
                    _lastX = root.X;
                    _lastY = root.Y;
                    if (!matches(root.Key.Identifier)) continue;
                    var limit = root.Units;
                    if (keep > 0)
                    {
                        long available = 0;
                        foreach (var mounted in cells)
                        {
                            available += mounted.Inventory.View.Usage.UnitsOfIdentifier(root.Key.Identifier);
                            if (available >= root.Units + keep) break;
                        }
                        limit = Math.Min(limit, available - keep);
                        if (limit <= 0) continue;
                    }

                    attempts++;
                    var result = inventory.ExtractSnapshot(stored, root, destination(limit), source);
                    if (result.StoppedBy.Outcome == TransferOutcome.Unowned)
                        throw new InvalidOperationException("Lost track of a hopper transfer.");
                    moved += result.ExtractedUnits;
                }
            }

            _lastX = _lastY = -1;
            if (++_page >= view.Pages.Count)
            {
                _cell++;
                _page = 0;
            }
            if (attempts == MaxAttempts) break;
        }
        HasMore = _cell < cells.Count;
        if (!HasMore) Reset();
        return moved;
    }

    private void Reset()
    {
        _cell = _page = 0;
        _lastX = _lastY = -1;
    }
}
