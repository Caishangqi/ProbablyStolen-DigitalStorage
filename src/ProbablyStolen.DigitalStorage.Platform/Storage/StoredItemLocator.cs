namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Finds which cell and stored root an item belongs to.</summary>
internal static class StoredItemLocator
{
    private const int MaxDepth = 16;

    /// <summary>
    /// Finds the cell and stored root of an item: the item itself when it lies on a cell page, otherwise the nearest
    /// item holding it that does. Returns null for an item not in storage.
    /// </summary>
    internal static (GameItem Cell, GameItem Root)? Locate(GameItem item)
    {
        var current = item;
        for (var depth = 0; current?.parentInventory is { } inventory && depth <= MaxDepth; depth++)
        {
            if (CellPages.CellOfStored(current, out _) is { } cell) return (cell, current);
            current = GraphUtils.FindParentType<GameItem>(inventory);
        }

        return null;
    }
}
