using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// The cell handlers of this session. Network code asks here, so a new cell family joins by registering a handler
/// rather than by changing the drive and mount code. Item cells are always handled.
/// </summary>
internal static class StorageCells
{
    private static readonly List<ICellHandler> Handlers = new() { BasicCellHandler.Instance };

    /// <summary>Registers a handler; a handler already registered is ignored.</summary>
    internal static void AddCellHandler(ICellHandler handler)
    {
        if (handler == null) throw new ArgumentNullException(nameof(handler));
        if (!Handlers.Contains(handler)) Handlers.Add(handler);
    }

    /// <summary>Removes a registered handler; item cells stay handled.</summary>
    internal static bool RemoveCellHandler(ICellHandler handler) =>
        !ReferenceEquals(handler, BasicCellHandler.Instance) && Handlers.Remove(handler);

    /// <summary>Gets whether some handler recognizes the item as a cell.</summary>
    internal static bool IsCellHandled(GameItem? cell) => GetHandler(cell) != null;

    /// <summary>Gets the handler that recognizes the item, or null.</summary>
    internal static ICellHandler? GetHandler(GameItem? cell)
    {
        if (cell == null) return null;
        foreach (var handler in Handlers)
            if (handler.IsCell(cell)) return handler;
        return null;
    }

    /// <summary>Opens a cell through its handler, or returns null when no handler opens it.</summary>
    internal static IStorageCell? GetCellInventory(GameItem cell, CellMountContext context) =>
        GetHandler(cell ?? throw new ArgumentNullException(nameof(cell)))?.GetCellInventory(cell, context);
}
