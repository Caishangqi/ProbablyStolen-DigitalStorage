using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Keeps items stored in a network out of the game's view of the items the player has at hand. The game finds those
/// through <c>PlayerStore.FindAllItem</c>, which walks into cell pages: without this, stored items would age every
/// night (spoiling, cold expiry) and stored hoppers, alarms and current converters would still work. Stored items keep
/// the state they were stored with, and taking one out resumes it from there without making up for the nights that
/// passed. Stolen heat is the exception: <see cref="StoredItemNightSettlement"/> cools the items the night's walk
/// left out.
/// </summary>
public static class StoredItemPresence
{
    /// <summary>Removes from <paramref name="items"/> every item lying on a cell page or inside such an item.</summary>
    /// <param name="items">The game's item list.</param>
    /// <param name="leftOut">Receives the removed items, or null.</param>
    public static void HideStored(List<GameItem>? items, List<GameItem>? leftOut = null) => FilterPlayerItems(items, leftOut, null);

    /// <summary>Filters a native scan and captures stored candidates only for the requesting call.</summary>
    public static void FilterPlayerItems(List<GameItem>? items, List<GameItem>? leftOut, object? state)
    {
        if (items == null || items.Count == 0) return;
        var known = new Dictionary<GameInventory, GameItem?>(InventoryComparer.Instance);
        try
        {
            // Decided for every item before removing any, so a failure leaves the game's list whole.
            var hidden = new bool[items.Count];
            var any = false;
            for (var index = 0; index < items.Count; index++)
            {
                hidden[index] = items[index] != null && StoredCell(items[index].parentInventory, known) != null;
                any |= hidden[index];
            }

            if (!any) return;
            if (state is OwnedItemLookup lookup)
            {
                try
                {
                    lookup.Collect(items, hidden, item => StoredCell(item.parentInventory, known) is { } cell && GeneralHelper.IsItemOwned(cell));
                }
                catch (Exception error)
                {
                    PlatformLogs.Current?.Storage.Warning("owned_item_lookup_failed", $"stored item lookup failed ({error.GetType().Name}).");
                }
            }

            var kept = 0;
            for (var index = 0; index < items.Count; index++)
            {
                if (!hidden[index]) items[kept++] = items[index];
                else leftOut?.Add(items[index]);
            }

            items.RemoveRange(kept, items.Count - kept);
        }
        catch (System.Exception error)
        {
            // The nightly cycle runs on this list; it must go on even if stored items then age this night.
            PlatformLogs.Current?.Storage.Warning("stored_presence_failed", $"stored items stayed visible to the game ({error.GetType().Name}).");
        }
    }

    /// <summary>Claims a pending presence check before the native scan can make any nested calls.</summary>
    public static object? BeginPlayerScan(PlayerStore store, bool owned) => OwnedItemLookup.Take(store, owned);

    /// <summary>Allows native liquid updates for containers outside storage cells.</summary>
    public static bool ShouldUpdateLiquid(GameItem? container)
    {
        try
        {
            return StoredCell(container?.parentInventory, known: null) == null;
        }
        catch (System.Exception error)
        {
            PlatformLogs.Current?.Storage.Warning("liquid_ownership_failed", $"liquid update could not check storage ownership ({error.GetType().Name}).");
            return true;
        }
    }

    /// <summary>Gets whether <paramref name="inventory"/> is a digital storage cell page or lies inside a stored item.</summary>
    internal static bool IsStoredInventory(GameInventory? inventory) => StoredCell(inventory, known: null) != null;

    // Each inventory is remembered for bulk scans, so items sharing containers cost one walk.
    private static GameItem? StoredCell(GameInventory? inventory, Dictionary<GameInventory, GameItem?>? known)
    {
        if (inventory == null) return null;
        if (known != null && known.TryGetValue(inventory, out var found)) return found;
        var owner = GraphUtils.FindParentType<GameItem>(inventory);
        var cell = IsPage(inventory, owner) ? owner : StoredCell(owner?.parentInventory, known);
        if (known != null) known[inventory] = cell;
        return cell;
    }

    // Only storage pages have insertion locked by this mod; the page list confirms it belongs to a cell.
    private static bool IsPage(GameInventory inventory, GameItem? owner)
    {
        if (inventory is not GameGridInventory page || !page.overrideLockInsert || owner == null ||
            !BasicCellHandler.IsCell(owner)) return false;
        var tabs = CellPages.Tabs(owner);
        if (tabs == null) return false;
        for (var index = 0; index < tabs.count; index++)
            if (ReferenceEquals(tabs.GetTabInventory(index), page)) return true;
        return false;
    }

    private sealed class InventoryComparer : IEqualityComparer<GameInventory>
    {
        internal static readonly InventoryComparer Instance = new();

        public bool Equals(GameInventory? left, GameInventory? right) => ReferenceEquals(left, right);

        public int GetHashCode(GameInventory inventory) => RuntimeHelpers.GetHashCode(inventory);
    }
}
