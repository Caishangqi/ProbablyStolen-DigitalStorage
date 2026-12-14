using System;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Recognizes fluid storage cells and opens them over their internal buckets.</summary>
internal sealed class FluidCellHandler : ICellHandler
{
    private FluidCellHandler()
    {
    }

    /// <summary>Gets the handler.</summary>
    internal static FluidCellHandler Instance { get; } = new();

    /// <summary>Gets whether an item is an assembled fluid cell with the storage component of its tier.</summary>
    public bool IsCell(GameItem? cell) => BasicCellHandler.IsAssembled(cell, CellFamily.Fluids);

    /// <summary>
    /// Opens a fluid cell for one storage operation. Returns null for cells that must not be mounted. Unlike an item
    /// cell, a protected fluid cell is not mounted at all: its buckets cannot be set apart page by page the way item
    /// roots can, so a record that does not check out keeps the whole cell out.
    /// </summary>
    public IStorageCell? GetCellInventory(GameItem cell, CellMountContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (!IsCell(cell) || SaveManager.IsDecoding || FluidCellTokens.IsSettling(cell) || CellPages.Tabs(cell) == null) return null;
        var health = CellHealth.Get(cell);
        if (health.Status is not (CellHealthStatus.Available or CellHealthStatus.CompactionBlocked or CellHealthStatus.ReadOnly))
            return null;
        var usage = FluidCellUsage.Of(CellFamily.Fluids.TierOfCell(cell.identifier)!);
        var upgrades = CellUpgradeInventory.Read(cell);
        if (!CellPages.IsComplete(cell) || FluidCellRestore.Read(cell, upgrades, out var partition, out _, out _) != null)
        {
            if (context.ProtectInvalidFluidRecord)
            {
                CellHealth.Set(cell, new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RecordInvalid));
                context.Diagnostics.Once(cell, LogVerbosity.Error, "cell_record_audit_failed",
                    "A cell was kept as it is because its record does not check out.",
                    () => CellLogFields.For(cell, LogField.Of("reason", "fluid_record")));
            }
            return null;
        }

        var state = health.Status == CellHealthStatus.ReadOnly ? CellWriteState.ExtractOnly : CellWriteState.Writable;
        return new FluidCellInventory(usage, partition!, new FluidBucketPort(cell, CreateBucket, context.Diagnostics), state, upgrades);
    }

    private static GameItem CreateBucket() => DirectoryMaster.GetFactory<GameItem>(FluidBucketItem.ItemId)();
}
