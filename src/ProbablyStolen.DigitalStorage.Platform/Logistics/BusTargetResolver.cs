using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Converts between bus target keys and native grids across the shop, fixed fixtures, third-party item trees, and
/// ownerless inventories. Persistent keys re-resolve across save and reload; anonymous ownerless slots bind to the
/// current loaded session and expire cleanly on reload rather than guessing another slot.
/// </summary>
internal sealed class BusTargetResolver
{
    private static readonly FieldInfo? SlotTooltipNameField =
        typeof(GameSlotInventory).GetField("tooltipName", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly ModText _text;
    private readonly InventoryPolicies? _sources;
    private readonly IContainerItemStrategy? _containers;

    internal BusTargetResolver(ModText text, Func<int> frame, InventoryPolicies? sources = null,
        IContainerItemStrategy? containers = null)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _sources = sources;
        _containers = containers;
        Registry = new LiveInventoryRegistry(frame ?? throw new ArgumentNullException(nameof(frame)));
    }

    /// <summary>Gets the live inventory registry backing this resolver.</summary>
    internal LiveInventoryRegistry Registry { get; }

    internal long InventoryPolicyRevision => _sources?.Revision ?? 0;

    /// <summary>Rotates the session token before a save loads or a new game starts.</summary>
    internal void ResetSession() => Registry.ResetSession();

    /// <summary>Allows another search after an event that may bring back missing targets.</summary>
    internal void Invalidate() => Registry.Invalidate();

    /// <summary>Registers a newly decoded item tree from native or third-party save restoration.</summary>
    internal void RegisterDecodedTree(GameItem? root) => Registry.RegisterDecodedTree(root);

    /// <summary>Registers a newly constructed inventory.</summary>
    internal void RegisterInventory(GameInventory? grid) => Registry.RegisterInventory(grid);

    /// <summary>Gets whether <paramref name="key"/> currently resolves to a valid inventory.</summary>
    internal bool CanResolve(BusTargetKey key, IOBusKind kind) =>
        TryResolve(key, kind, out var grid, out _) && grid != null;

    /// <summary>
    /// Creates the key of a grid the player dropped the target button on, or returns the localization key of why the
    /// grid cannot be a target.
    /// </summary>
    internal bool TryCreateKey(GameInventory? grid, IOBusKind kind, out BusTargetKey key, out string? refusalKey)
    {
        key = default;
        if (!BusInventoryEligibility.TryValidate(grid, kind, _sources, out refusalKey, out _)) return false;

        var target = grid!;
        Registry.RegisterInventory(target);
        var owner = target.GetParentItem();
        if (owner == null)
        {
            if (TryStoreGrid(target, out var shopGrid))
            {
                key = BusTargetKey.Store(shopGrid);
                return true;
            }

            if (!string.IsNullOrWhiteSpace(target.identifier))
            {
                if (Registry.CountNamedOwnerless(target.identifier!) > 1)
                {
                    refusalKey = "bus_refuse_ambiguous_grid";
                    return false;
                }

                key = BusTargetKey.NamedInventory(target.identifier!);
                return true;
            }

            key = Registry.GetOrAssignSessionKey(target);
            return true;
        }

        var ordinal = GridOrdinal(owner, target);
        var id = owner.GetUniqueID();
        if (ordinal < 0 || id == 0)
        {
            refusalKey = "bus_refuse_not_grid";
            return false;
        }

        Registry.Items.Register(owner);
        key = id < 0 ? BusTargetKey.Fixture(id, ordinal) : BusTargetKey.Item(id, ordinal);
        return true;
    }

    /// <summary>
    /// Decides what a drop links. A machine slot holding a usable liquid container moves liquid, and goes on with
    /// whichever container is put there later; without one it moves items. A liquid container lying in an ordinary grid
    /// is linked itself, and anything else links the whole grid for items.
    /// </summary>
    internal bool TryPlanLink(GameInventory? grid, GameItem? item, IOBusKind kind, out BusLinkPlan plan, out string? refusalKey)
    {
        plan = default;
        if (grid is not GameSlotInventory && item != null)
        {
            var refusal = Judge(item);
            if (refusal == ContainerRefusal.NotOwned)
            {
                refusalKey = "bus_refuse_not_owned";
                return false;
            }

            if (refusal == ContainerRefusal.None)
            {
                if (!BusInventoryEligibility.TryValidate(item.parentInventory, kind, _sources, out refusalKey, out _)) return false;
                if (item.GetUniqueID() is not (> 0 and var id))
                {
                    refusalKey = "bus_refuse_not_grid";
                    return false;
                }

                Registry.Items.Register(item);
                plan = new BusLinkPlan(BusTargetKey.Container(id), BusSlotContent.Fluids, ContainerPath(item), item);
                return true;
            }
        }

        if (!TryCreateKey(grid, kind, out var key, out refusalKey)) return false;
        var fluids = grid is GameSlotInventory { childItem: { } held } && Judge(held) == ContainerRefusal.None;
        plan = new BusLinkPlan(key, fluids ? BusSlotContent.Fluids : BusSlotContent.Items, Path(grid!));
        return true;
    }

    /// <summary>
    /// Finds the liquid container of a resolved fluid target: the linked container itself, or whichever usable container
    /// sits in the linked slot now. Null while a slot is empty or holds something else.
    /// </summary>
    internal GameItem? FindContainer(BusTargetKey key, GameInventory target)
    {
        var item = key.Kind == BusTargetKind.Container ? FindContainerItem(key) : (target as GameSlotInventory)?.childItem;
        return item != null && Judge(item) == ContainerRefusal.None ? item : null;
    }

    private ContainerRefusal Judge(GameItem item) => _containers?.Judge(item) ?? ContainerRefusal.NotContainer;

    /// <summary>Finds the item of a container key wherever it is, even while it cannot be used.</summary>
    internal GameItem? FindContainerItem(BusTargetKey key) =>
        key.Kind == BusTargetKind.Container && Registry.TryFindItem(key.UniqueId, out var item) ? item : null;

    /// <summary>Finds the grid of a key, or reports why it no longer resolves.</summary>
    internal bool TryResolve(BusTargetKey key, IOBusKind kind, out GameInventory? grid, out BusTargetLoss loss)
    {
        grid = null;
        GameInventory? candidate;
        switch (key.Kind)
        {
            case BusTargetKind.Store:
                if (key.StoreGrid is not { } shopGrid)
                {
                    loss = BusTargetLoss.NotGrid;
                    return false;
                }

                candidate = StoreInventory(shopGrid);
                if (candidate == null)
                {
                    loss = BusTargetLoss.NotGrid;
                    return false;
                }

                break;

            case BusTargetKind.Item:
            case BusTargetKind.Fixture:
                if (!Registry.TryFindItem(key.UniqueId, out var owner) || owner == null)
                {
                    loss = BusTargetLoss.ItemMissing;
                    return false;
                }

                var grids = OwnGrids(owner);
                if (key.GridOrdinal < 0 || key.GridOrdinal >= grids.Count)
                {
                    loss = BusTargetLoss.OrdinalOutOfRange;
                    return false;
                }

                candidate = grids[key.GridOrdinal];
                break;

            case BusTargetKind.Container:
                if (FindContainerItem(key) is not { } container)
                {
                    loss = BusTargetLoss.ItemMissing;
                    return false;
                }

                if (Judge(container) != ContainerRefusal.None)
                {
                    loss = BusTargetLoss.TargetInaccessible;
                    return false;
                }

                candidate = container.parentInventory;
                break;

            case BusTargetKind.NamedInventory:
                if (!Registry.TryResolveNamed(key.InventoryId, out candidate, out loss) || candidate == null) return false;
                break;

            case BusTargetKind.SessionInventory:
                if (!Registry.TryResolveSession(key.SessionToken, key.RuntimeId, out candidate, out loss) || candidate == null)
                    return false;
                break;

            default:
                loss = BusTargetLoss.NotGrid;
                return false;
        }

        if (!BusInventoryEligibility.TryValidate(candidate, kind, _sources, out _, out loss)) return false;
        grid = candidate;
        loss = BusTargetLoss.None;
        return true;
    }

    /// <summary>Describes where a grid is, from the outermost container or window down to the target grid.</summary>
    internal string Path(GameInventory grid)
    {
        if (grid == null) throw new ArgumentNullException(nameof(grid));
        var parts = new List<string>();
        GameInventory? current = grid;
        while (current != null)
        {
            var owner = current.GetParentItem();
            if (owner == null)
            {
                if (TryStoreGrid(current, out var shopGrid))
                    parts.Add(_text.Get(StoreKey(shopGrid)));
                else if (parts.Count == 0)
                    AddOwnerlessPathParts(current, parts);
                break;
            }

            var grids = OwnGrids(owner);
            var name = owner.GetDisplayName(preferCustomName: true);
            parts.Add(grids.Count > 1 ? _text.Get("bus_path_grid", name, IndexOf(grids, current) + 1) : name);
            current = owner.parentInventory;
        }

        if (parts.Count == 0) parts.Add(_text.Get("bus_path_external_slot"));
        parts.Reverse();
        return string.Join(" / ", parts);
    }

    /// <summary>Describes where a linked container is and what it is called.</summary>
    internal string ContainerPath(GameItem container)
    {
        var name = container.GetDisplayName(preferCustomName: true);
        return container.parentInventory is { } grid ? Path(grid) + " / " + name : name;
    }

    /// <summary>
    /// Gets an item's own grids in pre-order: grids and slots inside its window, without entering grids or child items.
    /// Adding modules or expanding a module bay reshapes an existing grid and keeps this order.
    /// </summary>
    internal static IReadOnlyList<GameInventory> OwnGrids(GameItem owner)
    {
        var grids = new List<GameInventory>();
        var additional = new List<GameInventory>();
        foreach (var child in owner.children) Collect(child, grids, additional, 0);
        grids.AddRange(additional);
        return grids;
    }

    internal IReadOnlyCollection<GameInventory> ContainerGridsIn(GameInventory grid) => _sources == null
        ? Array.Empty<GameInventory>()
        : grid.childItems.Where(item => item != null && _sources.IsContainer(item)).SelectMany(OwnGrids).ToArray();

    private void AddOwnerlessPathParts(GameInventory grid, List<string> reversedParts)
    {
        var slotLabel = ReadOwnerlessSlotLabel(grid);
        var windowTitle = ReadHostWindowTitle(grid);
        if (!string.IsNullOrEmpty(slotLabel)) reversedParts.Add(slotLabel!);
        if (!string.IsNullOrEmpty(windowTitle) && !string.Equals(windowTitle, slotLabel, StringComparison.Ordinal))
            reversedParts.Add(windowTitle!);
        if (reversedParts.Count == 0) reversedParts.Add(_text.Get("bus_path_external_slot"));
    }

    private static string? ReadOwnerlessSlotLabel(GameInventory grid)
    {
        if (grid is GameSlotInventory slot && SlotTooltipNameField?.GetValue(slot) is string tooltip)
        {
            var trimmed = tooltip.Trim().TrimStart('[').TrimEnd(']').Trim();
            if (trimmed.Length > 0) return trimmed;
        }

        if (!string.IsNullOrWhiteSpace(grid.identifier)) return grid.identifier!.Trim();
        return null;
    }

    private static string? ReadHostWindowTitle(GameInventory grid)
    {
        if (grid is not PixelElement { handler: var handler } || handler == null) return null;
        var title = handler.FindParentWindow()?.titleString?.Trim();
        return string.IsNullOrEmpty(title) ? null : title;
    }

    private static void Collect(GraphNodeStorage node, List<GameInventory> grids, List<GameInventory> additional, int depth)
    {
        // Native windows nest a few panels deep; the bound only protects against a malformed cycle.
        if (node == null || depth > 64) return;
        if (node is GameInventory inventory)
        {
            (inventory is GameGridInventory or GameSlotInventory ? grids : additional).Add(inventory);
            return;
        }

        if (node is GameItem) return;
        foreach (var child in node.children) Collect(child, grids, additional, depth + 1);
    }

    private static int GridOrdinal(GameItem owner, GameInventory grid) => IndexOf(OwnGrids(owner), grid);

    private static int IndexOf(IReadOnlyList<GameInventory> grids, GameInventory? grid)
    {
        for (var index = 0; index < grids.Count; index++)
            if (ReferenceEquals(grids[index], grid)) return index;
        return -1;
    }

    private static bool TryStoreGrid(GameInventory grid, out StoreGrid shopGrid)
    {
        var store = EmporiumEntry.Instance;
        shopGrid = StoreGrid.Main;
        if (store == null) return false;
        if (ReferenceEquals(grid, store.invElement)) shopGrid = StoreGrid.Main;
        else if (ReferenceEquals(grid, store.backInvinvElement)) shopGrid = StoreGrid.Back;
        else if (ReferenceEquals(grid, store.showcaseElement)) shopGrid = StoreGrid.Showcase;
        else if (ReferenceEquals(grid, store.hiddenElement)) shopGrid = StoreGrid.Hidden;
        else if (ReferenceEquals(grid, store.hirelingInv)) shopGrid = StoreGrid.Hireling;
        else if (ReferenceEquals(grid, store.afterhourInventory)) shopGrid = StoreGrid.AfterhourGround;
        else if (ReferenceEquals(grid, store.afterhourPocketSlotInvLeft)) shopGrid = StoreGrid.AfterhourLeft;
        else if (ReferenceEquals(grid, store.afterhourPocketSlotInvBackpack)) shopGrid = StoreGrid.AfterhourBackpack;
        else if (ReferenceEquals(grid, store.afterhourPocketSlotInvRight)) shopGrid = StoreGrid.AfterhourRight;
        else return false;
        return true;
    }

    // Read again on every use: shop grid properties can be replaced when the shop changes.
    private static GameInventory? StoreInventory(StoreGrid grid)
    {
        var store = EmporiumEntry.Instance;
        if (store == null) return null;
        return grid switch
        {
            StoreGrid.Main => store.invElement,
            StoreGrid.Back => store.backInvinvElement,
            StoreGrid.Showcase => store.showcaseElement,
            StoreGrid.Hidden => store.hiddenElement,
            StoreGrid.Hireling => store.hirelingInv,
            StoreGrid.AfterhourGround => store.afterhourInventory,
            StoreGrid.AfterhourLeft => store.afterhourPocketSlotInvLeft,
            StoreGrid.AfterhourBackpack => store.afterhourPocketSlotInvBackpack,
            StoreGrid.AfterhourRight => store.afterhourPocketSlotInvRight,
            _ => null,
        };
    }

    private static string StoreKey(StoreGrid grid) => grid switch
    {
        StoreGrid.Main => "bus_path_main",
        StoreGrid.Back => "bus_path_back",
        StoreGrid.Showcase => "bus_path_showcase",
        StoreGrid.Hidden => "bus_path_hidden",
        StoreGrid.Hireling => "bus_path_hireling",
        StoreGrid.AfterhourGround => "bus_path_afterhour_ground",
        StoreGrid.AfterhourLeft => "bus_path_afterhour_left",
        StoreGrid.AfterhourBackpack => "bus_path_afterhour_backpack",
        _ => "bus_path_afterhour_right",
    };
}
