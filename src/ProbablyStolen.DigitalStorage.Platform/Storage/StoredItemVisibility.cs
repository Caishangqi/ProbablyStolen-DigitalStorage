using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Decides which stored items the game's item scans see. The game has no per-frame item updates: items age, settle and
/// work as machines only when a scan (<c>PlayerStore.FindAllItem</c>, <c>EmporiumEntry.GetAllItems</c>,
/// <c>GetAllOwnedItems</c> or the list of items parked in the hidden stash) finds them, and all walk into cell pages.
/// During a <see cref="StoredScanKind.Simulation"/> scan, items in frozen cells are left out, so they keep the state
/// they were stored with and their machines do not run from inside a cell. Every other scan sees them, because they
/// are still the player's. Taking an item out resumes it from its stored state without making up for the nights that
/// passed.
/// </summary>
public static class StoredItemVisibility
{
    [ThreadStatic] private static List<GameItem>? _leftOut;

    /// <summary>Removes the items a simulation scan must not see from a native scan result.</summary>
    /// <param name="items">The scan result, changed in place.</param>
    public static void FilterScan(List<GameItem>? items)
    {
        if (StoredScan.Current != StoredScanKind.Simulation || items == null || items.Count == 0) return;
        var known = new Dictionary<GameInventory, GameItem?>(InventoryComparer.Instance);
        var frozen = new Dictionary<GameItem, bool>(ReferenceEquality<GameItem>.Instance);
        try
        {
            // Decided for every item before removing any, so a failure leaves the game's list whole.
            var hidden = new bool[items.Count];
            var any = false;
            for (var index = 0; index < items.Count; index++)
            {
                hidden[index] = items[index] != null && StoredCell(items[index].parentInventory, known) is { } cell &&
                    IsFrozen(cell, frozen);
                any |= hidden[index];
            }

            if (!any) return;
            var leftOut = _leftOut;
            var kept = 0;
            for (var index = 0; index < items.Count; index++)
            {
                if (!hidden[index]) items[kept++] = items[index];
                else leftOut?.Add(items[index]);
            }

            items.RemoveRange(kept, items.Count - kept);
        }
        catch (Exception error)
        {
            // The game's night and machines run on this list; they must go on even if stored items then take part.
            PlatformLogs.Current?.Storage.Warning("stored_visibility_failed", $"stored items stayed visible to a scan ({error.GetType().Name}).");
        }
    }

    /// <summary>
    /// Runs <paramref name="scan"/> and returns the items its simulation scans left out, each once. Scans nested in it,
    /// such as from another mod's patch, hand over the same list.
    /// </summary>
    internal static List<GameItem> CollectLeftOut(Action scan)
    {
        if (scan == null) throw new ArgumentNullException(nameof(scan));
        var outer = _leftOut;
        var leftOut = new List<GameItem>();
        _leftOut = leftOut;
        try
        {
            using (StoredScan.Simulation()) scan();
        }
        finally
        {
            _leftOut = outer;
        }

        var seen = new HashSet<GameItem>(ReferenceEquality<GameItem>.Instance);
        leftOut.RemoveAll(item => !seen.Add(item));
        return leftOut;
    }

    /// <summary>Allows native liquid updates for containers outside frozen storage cells.</summary>
    public static bool ShouldUpdateLiquid(GameItem? container)
    {
        try
        {
            return StoredCell(container?.parentInventory, known: null) is not { } cell || StoredCellCycle.Flows(cell);
        }
        catch (Exception error)
        {
            PlatformLogs.Current?.Storage.Warning("liquid_ownership_failed", $"liquid update could not check storage ownership ({error.GetType().Name}).");
            return true;
        }
    }

    /// <summary>Gets whether <paramref name="inventory"/> is a digital storage cell page or lies inside a stored item.</summary>
    internal static bool IsStoredInventory(GameInventory? inventory) => StoredCell(inventory, known: null) != null;

    private static bool IsFrozen(GameItem cell, Dictionary<GameItem, bool> frozen)
    {
        if (frozen.TryGetValue(cell, out var known)) return known;
        var value = !StoredCellCycle.Flows(cell);
        frozen[cell] = value;
        return value;
    }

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
            !StorageCells.IsCellHandled(owner)) return false;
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
