using System;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed partial class BasicCellHandler
{

    /// <summary>
    /// Gets a cell's inventory for one storage operation, over its loaded contents and current settings; the first use
    /// loads the contents. Returns null for cells that must not be mounted: locked, unavailable, still decoding, or
    /// unreadable. An unreadable cell becomes unavailable; it is never treated as empty.
    /// </summary>
    public IStorageCell? GetCellInventory(GameItem cell, CellMountContext context) => GetItemInventory(cell, context);

    /// <summary>Opens an item cell; see <see cref="GetCellInventory"/>.</summary>
    internal BasicCellInventory? GetItemInventory(GameItem cell, CellMountContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        var diagnostics = context.Diagnostics;
        if (!IsCell(cell) || SaveManager.IsDecoding || CellPages.Tabs(cell) == null) return null;
        var health = CellHealth.Get(cell);
        if (!health.IsMountable) return null;
        if (!CellTags.TryReadLayout(cell, out _))
        {
            CellHealth.Set(cell, new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.InvalidLayout));
            diagnostics.Once(cell, LogVerbosity.Error, "cell_layout_unreadable", "Cell roots were excluded because its layout cannot be verified.",
                () => CellLogFields.For(cell, LogField.Of("reason", "layout_unreadable")));
            return null;
        }
        try
        {
            var state = health.Status == CellHealthStatus.ReadOnly
                ? CellWriteState.ExtractOnly : CellWriteState.Writable;
            var view = LoadView(cell, state);
            if (CellPages.HasExcludedRoots(cell))
                diagnostics.Once(cell, LogVerbosity.Error, "cell_root_audit_failed", "Some roots were excluded because their ownership or footprint could not be verified.",
                    () => CellLogFields.For(cell, LogField.Of("reason", "root_audit_failed")));
            diagnostics.Once(cell, LogVerbosity.Verbose, "cell_mounted", "Cell mounted.", () =>
                CellLogFields.For(cell, LogField.Of("types", view.TypeCount), LogField.Of("area", view.Usage.AreaUnits)));
            return new BasicCellInventory(view,
                new CellRootPort(cell, StorageService.Identify, view, context.Operation, context.StillMounted, context.ItemStored));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            var reason = error is ArgumentException ? CellUnavailableReason.InvalidTypeLimit : CellUnavailableReason.RestoreFailed;
            if (reason == CellUnavailableReason.InvalidTypeLimit)
                CellHealth.Set(cell, new CellHealthState(CellHealthStatus.Unavailable, reason));
            else
                CellHealth.Set(cell, new CellHealthState(CellHealthStatus.Protected, reason));
            diagnostics.Once(cell, LogVerbosity.Error, "cell_read_failed", "Some cell roots could not be verified.",
                () => CellLogFields.For(cell, LogField.Of("reason", reason.ToString())), error);
            return null;
        }
    }
}
