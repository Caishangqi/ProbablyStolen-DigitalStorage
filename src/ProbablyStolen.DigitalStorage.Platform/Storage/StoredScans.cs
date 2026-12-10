using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// The only place this mod calls the game's item scans, each with the scan kind it needs. Machines and inventories the
/// mod works with must be placed, so those scans leave frozen stored items out; audits of cells and their contents must
/// see everything.
/// </summary>
internal static class StoredScans
{
    /// <summary>Gets the player's owned items that are placed or lie in flowing cells.</summary>
    internal static List<GameItem> Placed(PlayerStore store)
    {
        using (StoredScan.Simulation()) return store.FindAllItem(true);
    }

    /// <summary>Gets every item in the store, stored items included.</summary>
    internal static List<GameItem> Everything(EmporiumEntry store)
    {
        using (StoredScan.Presence()) return new List<GameItem>(store.GetAllItems());
    }

    /// <summary>Gets the owned items that the game's night pass leaves out because they lie in frozen cells.</summary>
    internal static List<GameItem> FrozenOwned(PlayerStore store) =>
        StoredItemVisibility.CollectLeftOut(() => store.FindAllItem(true));
}
