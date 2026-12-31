using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Finds visible <see cref="GameInventory"/> instances across shop windows,
/// item content windows, and custom/borrowed UI hierarchies so drag candidates and single-grid window frame drops work
/// uniformly for native and third-party inventories.
/// </summary>
internal static class VisibleInventoryScanner
{
    /// <summary>Enumerates distinct visible inventories currently active on screen.</summary>
    internal static IEnumerable<GameInventory> EnumerateVisible(LiveInventoryRegistry registry)
    {
        var seen = new HashSet<GameInventory>(ReferenceComparer.Instance);

        var store = EmporiumEntry.Instance;
        if (store != null)
        {
            foreach (var grid in new GameInventory?[]
                     {
                         store.invElement,
                         store.backInvinvElement,
                         store.showcaseElement,
                         store.hiddenElement,
                         store.hirelingInv,
                         store.afterhourInventory,
                         store.afterhourPocketSlotInvLeft,
                         store.afterhourPocketSlotInvBackpack,
                         store.afterhourPocketSlotInvRight,
                     })
            {
                if (grid == null || !IsVisible(grid) || !seen.Add(grid)) continue;
                registry.RegisterInventory(grid);
                yield return grid;
            }
        }

        if (PlayerStore.HasInstance)
        {
            foreach (var item in StoredScans.Placed(PlayerStore.Instance))
            {
                if (item?.contentWindow == null || !item.contentWindow.IsVisible()) continue;
                foreach (var grid in BusTargetResolver.OwnGrids(item))
                {
                    if (!IsVisible(grid) || !seen.Add(grid)) continue;
                    registry.RegisterInventory(grid);
                    yield return grid;
                }
            }
        }

        var windows = WindowsHandler.current?.visibleWindows;
        if (windows != null)
        {
            foreach (var window in windows)
            {
                if (window?.handler == null || !window.handler.gameObject.activeInHierarchy) continue;
                var nodes = window.handler.GetComponentsInChildren<TreeNodeRender>(includeInactive: false);
                if (nodes == null) continue;
                foreach (var node in nodes)
                {
                    if (node?.element is not GameInventory grid || !IsVisible(grid) || !seen.Add(grid)) continue;
                    registry.RegisterInventory(grid);
                    yield return grid;
                }
            }
        }

        foreach (var grid in registry.EnumerateLiveInventories())
        {
            if (!IsVisible(grid) || !seen.Add(grid)) continue;
            yield return grid;
        }
    }

    /// <summary>
    /// Returns the sole visible inventory rendered inside <paramref name="window"/> (including borrowed nodes), or null
    /// when none or more than one is visible.
    /// </summary>
    internal static GameInventory? SingleVisibleGrid(PixelWindow? window)
    {
        if (window?.handler == null || !window.handler.gameObject.activeInHierarchy) return null;
        var nodes = window.handler.GetComponentsInChildren<TreeNodeRender>(includeInactive: false);
        if (nodes == null) return null;

        GameInventory? sole = null;
        foreach (var node in nodes)
        {
            if (node?.element is not GameInventory grid || !IsVisible(grid)) continue;
            if (sole != null && !ReferenceEquals(sole, grid)) return null;
            sole = grid;
        }

        return sole;
    }

    /// <summary>Gets <paramref name="item"/> when it is on screen, otherwise the nearest visible item that contains it, or null.</summary>
    internal static GameItemElement? NearestVisible(GameItem? item)
    {
        for (; item != null; item = item.parentInventory?.GetParentItem())
            if (item is GameItemElement element && item.parentInventory != null && IsVisible(item.parentInventory)) return element;
        return null;
    }

    /// <summary>Gets whether <paramref name="grid"/> is alive and active in the Unity UI hierarchy.</summary>
    internal static bool IsVisible(GameInventory? grid) =>
        LiveInventoryRegistry.IsAlive(grid) && ((PixelElement)grid!).handler.gameObject.activeInHierarchy;

    private sealed class ReferenceComparer : IEqualityComparer<GameInventory>
    {
        internal static readonly ReferenceComparer Instance = new();

        public bool Equals(GameInventory? left, GameInventory? right) => ReferenceEquals(left, right);

        public int GetHashCode(GameInventory obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
