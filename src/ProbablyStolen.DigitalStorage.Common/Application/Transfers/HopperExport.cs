using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>Each activation shares one unit limit across all matches and keeps stock per identifier.</summary>
internal static class HopperExport
{
    internal const int MaxUnitsPerActivation = 63;

    internal static long Move<T>(IEnumerable<(T Cell, BasicCellInventory Inventory)> cells,
        Func<T, CellView, int, IRootSource> readPage, Func<string, bool> matches, int keep,
        Func<long, IRootSink> destination, Func<bool> canReceive, IActionSource source)
    {
        Dictionary<string, long>? stock = null;
        if (keep > 0)
        {
            cells = cells.ToArray();
            stock = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var mounted in cells)
            foreach (var pair in mounted.Inventory.View.Usage.Types)
                if (matches(pair.Key.Identifier))
                {
                    stock.TryGetValue(pair.Key.Identifier, out var units);
                    stock[pair.Key.Identifier] = checked(units + pair.Value.Units);
                }
        }
        long moved = 0;
        foreach (var (cell, inventory) in cells)
        {
            var view = inventory.View;
            for (var page = 0; page < view.Pages.Count; page++)
            {
                if (view.Pages[page].IsEmpty || view.Pages[page].IsProtected) continue;
                var stored = readPage(cell, view, page);
                foreach (var root in stored.Snapshot())
                {
                    var id = root.Key.Identifier;
                    if (!matches(id)) continue;
                    var limit = Math.Min(root.Units, MaxUnitsPerActivation - moved);
                    if (stock != null)
                    {
                        if (!stock.TryGetValue(id, out var units) || units <= keep) continue;
                        limit = Math.Min(limit, units - keep);
                    }
                    var result = inventory.ExtractSnapshot(stored, root, destination(limit), source);
                    if (result.StoppedBy.Outcome == TransferOutcome.Unowned)
                        throw new InvalidOperationException("Lost track of a hopper transfer.");
                    moved += result.ExtractedUnits;
                    if (moved == MaxUnitsPerActivation || result.ExtractedUnits > 0 && !canReceive()) return moved;
                    if (stock != null) stock[id] -= result.ExtractedUnits;
                }
            }
        }
        return moved;
    }
}
