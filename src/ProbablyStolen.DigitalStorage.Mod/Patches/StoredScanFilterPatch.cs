using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Leaves items in frozen cells out of the store's three item scans while the running code simulates the store. Other
/// scans, such as ownership checks, still see stored items. See <see cref="StoredItemVisibility"/>.
/// </summary>
internal static class StoredScanFilterPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.StoredScanFilter, GamePatchTier.Integrity,
        new GamePatch("PlayerStore.FindAllItem",
            () => AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.FindAllItem), new[] { typeof(bool) }),
            postfix: Method(nameof(FilterList))),
        new GamePatch("EmporiumEntry.GetAllItems",
            () => AccessTools.Method(typeof(EmporiumEntry), nameof(EmporiumEntry.GetAllItems), System.Type.EmptyTypes),
            postfix: Method(nameof(FilterList))),
        new GamePatch("EmporiumEntry.GetAllOwnedItems",
            () => AccessTools.Method(typeof(EmporiumEntry), nameof(EmporiumEntry.GetAllOwnedItems),
                new[] { typeof(bool), typeof(bool) }),
            postfix: Method(nameof(FilterList))));

    private static System.Reflection.MethodInfo Method(string name) => AccessTools.Method(typeof(StoredScanFilterPatch), name);

    // Last, so items other mods' postfixes add to the result are filtered too.
    [HarmonyPriority(Priority.Last)]
    private static void FilterList(List<GameItem> __result) => StoredItemVisibility.FilterScan(__result);
}
