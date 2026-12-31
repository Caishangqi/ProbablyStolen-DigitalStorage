using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Api.Integration;

/// <summary>Declares the inventory instances protected by one integration capability set.</summary>
public sealed class InventoryScope
{
    /// <summary>Creates an immutable scope. Selectors match by exact ordinal equality and are combined with OR.</summary>
    public InventoryScope(string pluginUid, IEnumerable<string>? inventoryTypeNames = null,
        IEnumerable<string>? owningItemIds = null, bool requiresLedger = false)
    {
        if (string.IsNullOrWhiteSpace(pluginUid)) throw new ArgumentException("A plugin uid is required.", nameof(pluginUid));
        PluginUid = pluginUid;
        InventoryTypeNames = CopySelectors(inventoryTypeNames, nameof(inventoryTypeNames));
        OwningItemIds = CopySelectors(owningItemIds, nameof(owningItemIds));
        if (InventoryTypeNames.Count == 0 && OwningItemIds.Count == 0)
            throw new ArgumentException("At least one inventory type or owning item selector is required.");
        RequiresLedger = requiresLedger;
    }

    /// <summary>Gets the integration plugin uid.</summary>
    public string PluginUid { get; }
    /// <summary>Gets exact runtime type full names.</summary>
    public IReadOnlyList<string> InventoryTypeNames { get; }
    /// <summary>Gets direct owning native item ids.</summary>
    public IReadOnlyList<string> OwningItemIds { get; }
    /// <summary>Gets whether managed input requires a ledger.</summary>
    public bool RequiresLedger { get; }

    private static IReadOnlyList<string> CopySelectors(IEnumerable<string>? values, string parameter)
    {
        var copy = (values ?? Array.Empty<string>()).ToArray();
        if (copy.Any(value => string.IsNullOrWhiteSpace(value)) || copy.Distinct(StringComparer.Ordinal).Count() != copy.Length)
            throw new ArgumentException("Selectors must be nonempty and unique.", parameter);
        return Array.AsReadOnly(copy);
    }
}

/// <summary>Identifies the operation requesting access.</summary>
public enum InventoryUse
{
    /// <summary>Import bus removes stock.</summary>
    BusImport,
    /// <summary>Export bus inserts stock.</summary>
    BusExport,
    /// <summary>The player drops a root into digital storage.</summary>
    TerminalStore,
}

/// <summary>Chooses how a matching inventory can be used.</summary>
public enum InventoryTargetDecision
{
    /// <summary>Use ordinary native transfer safeguards.</summary>
    Native,
    /// <summary>Use the registered capabilities for input and checked native placement for bus output.</summary>
    Managed,
    /// <summary>Keep the connection and refuse this operation.</summary>
    Denied,
}

/// <summary>Identifies what a managed inventory can supply.</summary>
public enum InventoryTransferMode
{
    /// <summary>Leave the selected root in place.</summary>
    Refused,
    /// <summary>Move the original root through native callbacks.</summary>
    Whole,
    /// <summary>Offer verified singles and leave the final unit represented by the original root.</summary>
    Singles,
}

/// <summary>Creates per-game target classification behavior.</summary>
public sealed class InventoryTargetPolicy
{
    /// <summary>Creates a target policy definition.</summary>
    public InventoryTargetPolicy(Func<IInventoryTargetPolicy> create) => Create = create ?? throw new ArgumentNullException(nameof(create));
    /// <summary>Gets the factory called on each active game scope.</summary>
    public Func<IInventoryTargetPolicy> Create { get; }
}

/// <summary>Classifies operations against one inventory instance.</summary>
public interface IInventoryTargetPolicy
{
    /// <summary>Classifies access without mutating the inventory.</summary>
    InventoryTargetDecision Classify(GameInventory inventory, InventoryUse use);
}

/// <summary>Creates per-game transfer behavior for protected inventories.</summary>
public sealed class InventoryTransferPolicy
{
    /// <summary>Creates a transfer policy definition.</summary>
    public InventoryTransferPolicy(Func<IInventoryTransferPolicy> create) => Create = create ?? throw new ArgumentNullException(nameof(create));
    /// <summary>Gets the factory called on each active game scope.</summary>
    public Func<IInventoryTransferPolicy> Create { get; }
}

/// <summary>Supplies the managed input policy for one active game scope.</summary>
public interface IInventoryTransferPolicy
{
    /// <summary>Checks the permitted move without mutating stock.</summary>
    InventoryTransferMode GetTransfer(GameItem root, bool automated);
    /// <summary>Reserves the root for a synchronous transfer. Null refuses the operation.</summary>
    IDisposable? Reserve(GameItem root);
    /// <summary>Creates one detached unit without debiting the source. The caller verifies and owns the draft.</summary>
    GameItem? CreateUnit(GameItem root);
}

/// <summary>Creates per-game stock and debit evidence behavior for protected inventories.</summary>
public sealed class InventoryLedger
{
    /// <summary>Creates a ledger definition.</summary>
    public InventoryLedger(Func<IInventoryLedger> create) => Create = create ?? throw new ArgumentNullException(nameof(create));
    /// <summary>Gets the factory called on each active game scope.</summary>
    public Func<IInventoryLedger> Create { get; }
}

/// <summary>Reads stock accounting and debit evidence for managed input.</summary>
public interface IInventoryLedger
{
    /// <summary>Reads units for keep accounting, counting backing units once. Null uses native root counts.</summary>
    int? GetImportStock(GameInventory inventory, string itemId);
    /// <summary>Returns false for unresolved backing evidence. Success with a null offer describes an ordinary root.</summary>
    bool TryReadOffer(GameItem item, out IInventoryOffer? offer);
}

/// <summary>Describes one selected display root and its backing stock for a synchronous transfer.</summary>
public interface IInventoryOffer
{
    /// <summary>Gets the original backing root.</summary>
    GameItem BackingRoot { get; }
    /// <summary>Gets the original inventory of the backing root.</summary>
    GameInventory BackingInventory { get; }
    /// <summary>Checks the exact original offer and backing link.</summary>
    bool IsLinked { get; }
    /// <summary>Checks native withdrawal of that exact pair.</summary>
    bool WasWithdrawn { get; }
}

/// <summary>
/// Creates per-game access to items that hold a count of one kind of item. It shares its id with an
/// <see cref="InventoryScope"/>, whose owning item ids name the containers. Terminals and Import Buses store the
/// contents one by one and leave the container; <see cref="Storage.IStorage.Insert"/> stores the container whole.
/// </summary>
public sealed class InventoryContainer
{
    /// <summary>Creates a container definition.</summary>
    public InventoryContainer(Func<IInventoryContainer> create) => Create = create ?? throw new ArgumentNullException(nameof(create));
    /// <summary>Gets the factory called on each active game scope.</summary>
    public Func<IInventoryContainer> Create { get; }
}

/// <summary>Moves single units between a container and storage.</summary>
public interface IInventoryContainer
{
    /// <summary>Gets the live item whose unit count is the container's stock, or null when it is empty. Must not change it.</summary>
    GameItem? GetStock(GameItem container);
    /// <summary>Takes one unit out as an ordinary item without an inventory. Null means that nothing was taken.</summary>
    GameItem? TakeOne(GameItem container);
    /// <summary>Puts a unit from <see cref="TakeOne"/> back. False leaves the container and the unit unchanged.</summary>
    bool PutBack(GameItem container, GameItem unit);
}
