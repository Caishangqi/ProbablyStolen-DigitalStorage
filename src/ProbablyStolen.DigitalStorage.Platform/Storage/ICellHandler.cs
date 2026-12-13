using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Recognizes one family of storage cells and opens their inventories.</summary>
internal interface ICellHandler
{
    /// <summary>Gets whether the item is an assembled cell this handler opens.</summary>
    bool IsCell(GameItem? cell);

    /// <summary>
    /// Opens the cell for one operation, or returns null when it must not be mounted: locked, unavailable, still
    /// decoding, or unreadable. An unreadable cell is never opened as empty.
    /// </summary>
    IStorageCell? GetCellInventory(GameItem cell, CellMountContext context);
}
