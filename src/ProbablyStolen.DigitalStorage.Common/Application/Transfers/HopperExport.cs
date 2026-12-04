using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>Each activation shares one unit limit across all matches and keeps stock per identifier.</summary>
internal static class HopperExport
{
    private const int MaxUnitsPerActivation = 63;

    internal static long Move(IEnumerable<BasicCellInventory> cells, Func<string, bool> matches, int keep,
        Func<long, IRootSink> destination, IActionSource source)
    {
        var roots = (from cell in cells
                     from key in cell.View.Usage.Types.Keys
                     where matches(key.Identifier)
                     let stored = cell.StoredRoots(key)
                     from root in stored.Snapshot()
                     select (cell, stored, root)).ToLookup(entry => entry.root.Key.Identifier);
        long moved = 0;
        foreach (var group in roots)
        {
            var remaining = Math.Min(group.Sum(entry => entry.root.Units) - keep, MaxUnitsPerActivation - moved);
            foreach (var (cell, stored, root) in group)
            {
                if (remaining <= 0) break;
                var result = cell.ExtractSnapshot(stored, root, destination(Math.Min(root.Units, remaining)), source);
                if (result.StoppedBy.Outcome == TransferOutcome.Unowned)
                    throw new InvalidOperationException("Lost track of a hopper transfer.");
                moved += result.ExtractedUnits;
                if (moved == MaxUnitsPerActivation) return moved;
                remaining -= result.ExtractedUnits;
            }
        }
        return moved;
    }
}
