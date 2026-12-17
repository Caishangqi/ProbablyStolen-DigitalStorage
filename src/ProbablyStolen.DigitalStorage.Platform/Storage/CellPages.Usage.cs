namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal static partial class CellPages
{
    internal static void NotifyLayoutWritten(GameItem cell, bool contentsFollow)
    {
        if (FluidCellTokens.IsSettling(cell)) return;
        if (!contentsFollow) BasicCellHandler.Instance.Invalidate(cell);
        CellChangeEvents.Contents(cell, usageChanged: true);
    }

    internal static GameItem? OwnerOfPage(GameInventory? page) => page is GameGridInventory
    {
        overrideLockInsert: true,
        parent: MachineryPanelRow { parent: PixelWindow { parentItems.Count: 1 } window } row
    } && ReferenceEquals(window.childElement, row) ? window.parentItems[0] : null;

    internal static void QueueInventoryChange(GameItem cell) => CellChangeEvents.Contents(cell, usageChanged: false);

    internal static void NotifyContentsChanged(GameItem cell) => CellChangeEvents.Contents(cell, usageChanged: true);

    internal static void ObserveRootChanges(GameGridInventory page)
    {
        // The grid's end callbacks run after it updates the root list and ownership. Defer reading until the move ends.
        // This mod's own moves update the loaded contents themselves; any other change leaves them behind the pages.
        void NotifyRootChange(GameItem item)
        {
            StoredRootKeys.Forget(item);
            if (SaveManager.IsDecoding || OwnerOfPage(page) is not { } cell || FluidCellTokens.IsSettling(cell)) return;
            if (!NativeItemMove.IsMoving(cell, item)) LeftBehind(cell);
            CellChangeEvents.Contents(cell, usageChanged: true);
        }

        page.onSlotAddItemEndFunc += (item, _, _) => NotifyRootChange(item);
        page.onSlotRemoveItemEndFunc += (item, _, _) => NotifyRootChange(item);
        page.onSlotChangeAmountItemFunc += (item, _, _) =>
        {
            if (SaveManager.IsDecoding || OwnerOfPage(page) is not { } cell || FluidCellTokens.IsSettling(cell)) return;
            StoredRootKeys.Forget(item);
            // The root stays in its slot, so only that slot is recounted.
            if (!NativeItemMove.IsMoving(cell, item) && !StoredItemChangePipeline.TryRecheck(cell, item)) LeftBehind(cell);
            QueueInventoryChange(cell);
        };
    }

    // A page change outside this mod's moves: the loaded contents and the saved record no longer follow the pages.
    private static void LeftBehind(GameItem cell)
    {
        BasicCellHandler.Instance.Invalidate(cell);
        CellContentsTag.Distrust(cell);
    }
}
