using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Converts between bus target keys and native grids. Grids are found again from the shop on every use: shop grids by
/// their place in the store, item grids by the owning item's saved unique id and the grid's pre-order position among
/// that item's own grids, so a key survives saving and loading.
/// </summary>
internal sealed class BusTargetResolver
{
    private readonly ModText _text;
    private readonly Func<int> _frame;
    private Dictionary<int, GameItem>? _items;
    private int _itemsFrame = -1;

    internal BusTargetResolver(ModText text, Func<int> frame)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _frame = frame ?? throw new ArgumentNullException(nameof(frame));
    }

    /// <summary>
    /// Creates the key of a grid the player dropped the target button on, or returns the localization key of why the
    /// grid cannot be a target.
    /// </summary>
    internal bool TryCreateKey(GameInventory? grid, out BusTargetKey key, out string? refusalKey)
    {
        key = default;
        refusalKey = null;
        if (grid is not (GameGridInventory or GameSlotInventory))
        {
            refusalKey = "bus_refuse_not_grid";
            return false;
        }

        var store = EmporiumEntry.Instance;
        if (store != null && ReferenceEquals(grid, store.frontInvinvElement))
        {
            // The front counter is emptied every night.
            refusalKey = "bus_refuse_front_counter";
            return false;
        }

        var owner = grid.GetParentItem();
        if (owner == null)
        {
            if (TryStoreGrid(grid, out var shopGrid))
            {
                key = BusTargetKey.Store(shopGrid);
                return true;
            }

            refusalKey = "bus_refuse_store_grid";
            return false;
        }

        for (var item = owner; item != null; item = item.parentInventory?.GetParentItem())
        {
            if (!NativeNetworkScanner.IsNetworkMachine(item)) continue;
            // Moving from a network machine into its own network would loop items or empty module bays.
            refusalKey = "bus_refuse_network_machine";
            return false;
        }

        if (!IsInShop(owner))
        {
            refusalKey = "bus_refuse_outside_shop";
            return false;
        }

        var ordinal = GridOrdinal(owner, grid);
        var id = owner.GetUniqueID();
        if (ordinal < 0 || id <= 0)
        {
            refusalKey = "bus_refuse_not_grid";
            return false;
        }

        key = BusTargetKey.Item(id, ordinal);
        return true;
    }

    /// <summary>Finds the grid of a key, or reports why it no longer resolves.</summary>
    internal bool TryResolve(BusTargetKey key, out GameInventory? grid, out BusTargetLoss loss)
    {
        grid = null;
        if (key.StoreGrid is { } shopGrid)
        {
            grid = StoreInventory(shopGrid);
            loss = grid == null ? BusTargetLoss.NotGrid : BusTargetLoss.None;
            return grid != null;
        }

        if (!Items().TryGetValue(key.UniqueId, out var owner) || owner == null)
        {
            loss = BusTargetLoss.ItemMissing;
            return false;
        }

        var grids = OwnGrids(owner);
        if (key.GridOrdinal >= grids.Count)
        {
            loss = BusTargetLoss.OrdinalOutOfRange;
            return false;
        }

        grid = grids[key.GridOrdinal];
        loss = BusTargetLoss.None;
        return true;
    }

    /// <summary>Describes where a grid is, from the shop grid down to the innermost item.</summary>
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
                parts.Add(TryStoreGrid(current, out var shopGrid) ? _text.Get(StoreKey(shopGrid)) : _text.Get("bus_path_unknown"));
                break;
            }

            var grids = OwnGrids(owner);
            var name = owner.GetDisplayName(preferCustomName: true);
            parts.Add(grids.Count > 1 ? _text.Get("bus_path_grid", name, IndexOf(grids, current) + 1) : name);
            current = owner.parentInventory;
        }

        parts.Reverse();
        return string.Join(" / ", parts);
    }

    /// <summary>Forgets the item lookup of this frame, as after items were moved.</summary>
    internal void Invalidate() => _itemsFrame = -1;

    private Dictionary<int, GameItem> Items()
    {
        var frame = _frame();
        if (_items != null && _itemsFrame == frame) return _items;
        var items = new Dictionary<int, GameItem>();
        if (PlayerStore.HasInstance)
            foreach (var item in PlayerStore.Instance.FindAllItem())
                if (item != null && item.uniqueId > 0 && !items.ContainsKey(item.uniqueId)) items.Add(item.uniqueId, item);
        _items = items;
        _itemsFrame = frame;
        return items;
    }

    private bool IsInShop(GameItem owner) => Items().TryGetValue(owner.uniqueId, out var found) && ReferenceEquals(found, owner);

    /// <summary>
    /// Gets an item's own grids in pre-order: grids and slots inside its window, without entering grids or child items.
    /// Adding modules or expanding a module bay reshapes an existing grid and keeps this order.
    /// </summary>
    internal static IReadOnlyList<GameInventory> OwnGrids(GameItem owner)
    {
        var grids = new List<GameInventory>();
        foreach (var child in owner.children) Collect(child, grids, 0);
        return grids;
    }

    private static void Collect(GraphNodeStorage node, List<GameInventory> grids, int depth)
    {
        // Native windows nest a few panels deep; the bound only protects against a malformed cycle.
        if (node == null || depth > 64) return;
        if (node is GameGridInventory or GameSlotInventory)
        {
            grids.Add((GameInventory)node);
            return;
        }

        if (node is GameInventory or GameItem) return;
        foreach (var child in node.children) Collect(child, grids, depth + 1);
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
        else return false;
        return true;
    }

    // Read again on every use: the main grid property can be replaced when the shop changes.
    private static GameInventory? StoreInventory(StoreGrid grid)
    {
        var store = EmporiumEntry.Instance;
        if (store == null) return null;
        return grid switch
        {
            StoreGrid.Main => store.invElement,
            StoreGrid.Back => store.backInvinvElement,
            _ => store.showcaseElement
        };
    }

    private static string StoreKey(StoreGrid grid) => grid switch
    {
        StoreGrid.Main => "bus_path_main",
        StoreGrid.Back => "bus_path_back",
        _ => "bus_path_showcase"
    };
}
