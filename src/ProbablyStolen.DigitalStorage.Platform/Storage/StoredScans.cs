using System;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// The only place this mod calls the game's item scans, each with the scan kind it needs. Machines and inventories the
/// mod works with must be placed, so those scans leave frozen stored items out; audits of cells and their contents must
/// see everything.
/// </summary>
internal static class StoredScans
{
    // Holds the hidden stash while the player is home, outside every store inventory. Not every build has it.
    private static readonly Func<EmporiumEntry, GameGridInventory?>? StashHolder =
        (Func<EmporiumEntry, GameGridInventory?>?)AccessTools.PropertyGetter(typeof(EmporiumEntry), "stashHolderElement")
            ?.CreateDelegate(typeof(Func<EmporiumEntry, GameGridInventory?>));

    internal static bool HasHiddenStash => StashHolder != null;

    /// <summary>Gets the player's owned items that are placed or lie in flowing cells.</summary>
    internal static List<GameItem> Placed(PlayerStore store)
    {
        using (StoredScan.Simulation()) return store.FindAllItem(true);
    }

    /// <summary>Gets every item in the store and in the parked hidden stash, stored items included.</summary>
    internal static List<GameItem> Everything(EmporiumEntry store)
    {
        using (StoredScan.Presence())
        {
            var items = new List<GameItem>(store.GetAllItems());
            items.AddRange(Parked(store));
            return items;
        }
    }

    /// <summary>Gets the owned items that the game's night pass leaves out because they lie in frozen cells.</summary>
    internal static List<GameItem> FrozenOwned(PlayerStore store)
    {
        var leftOut = StoredItemVisibility.CollectLeftOut(() =>
        {
            store.FindAllItem(true);
            if (EmporiumEntry.Instance is { } entry) StoredItemVisibility.FilterScan(Parked(entry));
        });
        // The parked list also holds items that are not the player's, which the night pass skips.
        leftOut.RemoveAll(item => !GeneralHelper.IsItemOwned(item));
        return leftOut;
    }

    private static List<GameItem> Parked(EmporiumEntry store) => StashHolder?.Invoke(store) is { } holder
        ? GraphUtils.FindAllChildrenType<GameItem>(holder)
        : new List<GameItem>();
}
