namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Connection state of one bus slot.</summary>
public enum BusTargetStatus
{
    /// <summary>The target resolves to a grid; an empty grid still counts as connected.</summary>
    Connected,
    /// <summary>The target can no longer be resolved; the slot keeps its key until the player relinks or clears it.</summary>
    Lost,
}

/// <summary>Why a saved target no longer resolves.</summary>
public enum BusTargetLoss
{
    /// <summary>The target resolves.</summary>
    None,
    /// <summary>No item with the saved unique id can be found.</summary>
    ItemMissing,
    /// <summary>The item has fewer grids than the saved ordinal.</summary>
    OrdinalOutOfRange,
    /// <summary>The element at the saved position is no longer a grid.</summary>
    NotGrid,
    /// <summary>The target exists but is no longer player-accessible (unowned, inside a cell, or inside a network machine).</summary>
    TargetInaccessible,
    /// <summary>No live ownerless inventory with the saved identifier exists.</summary>
    InventoryMissing,
    /// <summary>More than one live ownerless inventory shares the saved identifier.</summary>
    AmbiguousInventory,
    /// <summary>The target was bound to an anonymous inventory from a prior loaded session.</summary>
    SessionExpired,
}
