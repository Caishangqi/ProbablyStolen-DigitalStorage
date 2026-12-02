using System;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal static partial class CellPages
{
    internal static event Action<GameItem>? UsageChanged;
    internal static event Action<GameItem>? InventoryChanged;

    internal static void NotifyLayoutWritten(GameItem cell, bool contentsFollow)
    {
        if (!contentsFollow) BasicCellHandler.Invalidate(cell);
        NotifyUsageChanged(cell);
    }

    internal static GameItem? OwnerOfPage(GameInventory? page) => page is GameGridInventory
    {
        overrideLockInsert: true,
        parent: MachineryPanelRow { parent: PixelWindow { parentItems.Count: 1 } window } row
    } && ReferenceEquals(window.childElement, row) ? window.parentItems[0] : null;

    internal static void QueueInventoryChange(GameItem cell)
    {
        BasicCellHandler.NoteChange(cell);
        if (InventoryChanged is not { } handlers) return;
        foreach (Action<GameItem> handler in handlers.GetInvocationList())
        {
            try { handler(cell); }
            catch (Exception error) { ReportListenerFailure(error); }
        }
    }

    private static void NotifyUsageChanged(GameItem cell)
    {
        QueueInventoryChange(cell);
        if (UsageChanged is not { } handlers) return;
        foreach (Action<GameItem> handler in handlers.GetInvocationList())
        {
            try { handler(cell); }
            catch (Exception error) { ReportListenerFailure(error); }
        }
    }

    private static void ReportListenerFailure(Exception error) =>
        PlatformLogs.Current?.Storage.Warning("cell_usage_listener_failed", $"Cell usage listener failed ({error.GetType().Name}).");

    internal static void ObserveRootChanges(GameGridInventory page)
    {
        // The grid's end callbacks run after it updates the root list and ownership. Defer reading until the move ends.
        // This mod's own moves update the loaded contents themselves; any other change leaves them behind the pages.
        void NotifyRootChange(GameItem item)
        {
            StoredRootKeys.Forget(item);
            if (OwnerOfPage(page) is not { } cell) return;
            if (!NativeItemMove.IsMoving(cell)) BasicCellHandler.Invalidate(cell);
            NotifyUsageChanged(cell);
        }

        page.onSlotAddItemEndFunc += (item, _, _) => NotifyRootChange(item);
        page.onSlotRemoveItemEndFunc += (item, _, _) => NotifyRootChange(item);
        page.onSlotChangeAmountItemFunc += (item, _, _) =>
        {
            if (OwnerOfPage(page) is not { } cell) return;
            StoredRootKeys.Forget(item);
            if (!NativeItemMove.IsMoving(cell)) BasicCellHandler.Invalidate(cell);
            QueueInventoryChange(cell);
        };
    }
}
