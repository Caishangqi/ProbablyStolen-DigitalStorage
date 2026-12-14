using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal static class WorkbenchCellSummary
{
    internal static string Render(GameItem? cell, string? notice, ModText text,
        Func<GameItem, CellStatusSnapshot?> findUsage, Action<Exception> reportError)
    {
        if (cell == null) return notice ?? text.Get("workbench_status_empty");
        var first = notice ?? cell.GetDisplayName(preferCustomName: true);
        try
        {
            if (findUsage(cell) is not { } snapshot) return first;
            return first + "\n" + string.Join("\n", CellLore.Lines(snapshot).Select(line => text.Get(line.Key, line.Arguments)));
        }
        catch (Exception error)
        {
            reportError(error);
            return first;
        }
    }
}
