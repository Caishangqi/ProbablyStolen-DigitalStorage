namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Identifies how a bus target inventory is located.</summary>
public enum BusTargetKind
{
    /// <summary>A player-accessible shop-level inventory on <c>EmporiumEntry</c>.</summary>
    Store,

    /// <summary>A grid inside a fixed native shop fixture identified by its negative unique id.</summary>
    Fixture,

    /// <summary>A grid inside a persistent item identified by its positive unique id.</summary>
    Item,

    /// <summary>An ownerless inventory identified by a unique non-empty <c>GameInventory.identifier</c>.</summary>
    NamedInventory,

    /// <summary>An anonymous ownerless inventory valid only within one loaded game session.</summary>
    SessionInventory,

    /// <summary>A liquid container identified by its positive unique id, wherever it lies.</summary>
    Container,
}
