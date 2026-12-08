using System;

namespace ProbablyStolen.DigitalStorage.Api.Integration;

/// <summary>Registers a native inventory source that is available only while its integration and game are active.</summary>
public interface INativeInventorySourceRegistration : IIntegrationRegistration
{
    /// <summary>Registers the source. The host owns activation, withdrawal and fault isolation.</summary>
    void AddInventorySource(INativeInventorySource source);

    /// <summary>Rejects registration and reports the lowercase reason code at error severity.</summary>
    void FailInventorySource(string reason);
}

/// <summary>How the source can supply a selected native root.</summary>
public enum NativeSourceTransfer
{
    /// <summary>The source does not claim the root.</summary>
    NoMatch,
    /// <summary>The claimed root cannot move now.</summary>
    Refused,
    /// <summary>Move the original root through its native inventory callbacks.</summary>
    Whole,
    /// <summary>Offer independently verified singles and keep the final unit as the original root.</summary>
    Singles
}

/// <summary>Provides source-specific native stock behavior to terminal drops and import buses on the main thread.</summary>
public interface INativeInventorySource
{
    /// <summary>Recognizes a genuine inventory subclass for import, subject to the host's other target checks.</summary>
    bool IsImportInventory(GameInventory inventory);

    /// <summary>
    /// Reads a root's transfer mode. This must not change the source or destination. A refused root must not fall back
    /// to ordinary storage. A port can apply different restrictions to an automated import and a player drop.
    /// </summary>
    NativeSourceTransfer GetTransfer(GameItem root, bool automated);

    /// <summary>
    /// Reads the total for managed keep accounting, including held and refused stock, and counts backing units once.
    /// Return null to use ordinary whole-root keep accounting.
    /// </summary>
    int? GetImportStock(GameInventory inventory, string itemId);

    /// <summary>
    /// Acquires a synchronous reservation preventing reentrant consumption of the same root or an offer backed by it.
    /// A null reservation refuses the transfer. Callbacks release the reservation when disposed.
    /// </summary>
    IDisposable? Reserve(GameItem root);

    /// <summary>
    /// Creates one detached candidate from the root, without debiting or otherwise changing the source. The host
    /// owns the candidate and verifies its exact state before offering it. Return null if no candidate can be made.
    /// </summary>
    GameItem? CreateUnit(GameItem root);
}

/// <summary>Optionally admits a native inventory subclass as an export bus target while the source is active.</summary>
public interface INativeExportInventorySource : INativeInventorySource
{
    /// <summary>Recognizes an export target, subject to the host's other target and insertion checks.</summary>
    bool IsExportInventory(GameInventory inventory);
}

/// <summary>Provides the native accounting evidence for inventories that publish a unit backed by a separate root.</summary>
public interface INativeStockOfferSource : INativeInventorySource
{
    /// <summary>
    /// Reads the selected offer. Null with a successful result denotes a standalone root. False means the backing
    /// relationship cannot safely be resolved and the host must leave the item in place.
    /// </summary>
    bool TryReadOffer(GameItem item, out INativeStockOffer? offer);
}

/// <summary>The selected offer's native link, kept only during a synchronous transfer.</summary>
public interface INativeStockOffer
{
    /// <summary>Gets the selected offer's original backing root.</summary>
    GameItem BackingRoot { get; }

    /// <summary>Gets the backing root's original native inventory.</summary>
    GameInventory BackingInventory { get; }

    /// <summary>Reads whether the native offer is still linked to that exact backing root.</summary>
    bool IsLinked { get; }

    /// <summary>Reads whether the native removal callback recorded withdrawal of that exact offer and backing pair.</summary>
    bool WasWithdrawn { get; }
}
