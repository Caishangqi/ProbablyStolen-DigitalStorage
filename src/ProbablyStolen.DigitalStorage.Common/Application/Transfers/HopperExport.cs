using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>One native activation visits each matching physical stack once, sharing its keep across variants and cells.</summary>
internal static class HopperExport
{
    internal static long Move(IEnumerable<BasicCellInventory> cells, ISet<string> allowed, int keep,
        Func<long, IRootSink> destination, IActionSource source)
    {
        var roots = (from cell in cells
                     from key in cell.View.Usage.Types.Keys
                     where allowed.Contains(key.Identifier)
                     let stored = cell.StoredRoots(key)
                     from root in stored.Snapshot()
                     select (cell, stored, root)).ToLookup(entry => entry.root.Key.Identifier);
        long moved = 0;
        foreach (var group in roots)
        {
            var remaining = group.Sum(entry => entry.root.Units) - keep;
            foreach (var (cell, stored, root) in group)
            {
                if (remaining <= 0) break;
                var result = cell.ExtractSnapshot(stored, root, destination(Math.Min(root.Units, remaining)), source);
                if (result.StoppedBy.Outcome == TransferOutcome.Unowned)
                    throw new InvalidOperationException("Lost track of a hopper transfer.");
                moved += result.ExtractedUnits;
                remaining -= result.ExtractedUnits;
            }
        }
        return moved;
    }
}
