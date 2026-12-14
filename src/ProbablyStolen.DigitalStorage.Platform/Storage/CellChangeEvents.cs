using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal readonly struct CellContentsChanged
{
    internal CellContentsChanged(GameItem cell, bool usageChanged) => (Cell, UsageChanged) = (cell, usageChanged);
    internal GameItem Cell { get; }
    internal bool UsageChanged { get; }
}
internal readonly struct CellPartitionCommitted
{
    internal CellPartitionCommitted(GameItem cell) => Cell = cell;
    internal GameItem Cell { get; }
}
internal readonly struct CellModulesChanged
{
    internal CellModulesChanged(GameItem cell) => Cell = cell;
    internal GameItem Cell { get; }
}

internal static class CellChangeEvents
{
    internal static StorageEventBus? Bus { get; set; }

    internal static void Contents(GameItem cell, bool usageChanged)
    {
        if (SaveManager.IsDecoding || FluidCellTokens.IsSettling(cell)) return;
        Advance(cell);
        Bus?.Post(new CellContentsChanged(cell, usageChanged));
    }

    internal static void Partition(GameItem cell)
    {
        if (SaveManager.IsDecoding) return;
        Advance(cell);
        Bus?.Post(new CellPartitionCommitted(cell));
    }

    internal static void Modules(GameItem cell)
    {
        if (SaveManager.IsDecoding) return;
        Advance(cell);
        Bus?.Post(new CellModulesChanged(cell));
    }

    private static void Advance(GameItem cell)
    {
        BasicCellHandler.Instance.NoteChange(cell);
        if (CellFamily.Of(cell.identifier) == CellFamily.Fluids) FluidCellTokens.Touch();
    }
}
