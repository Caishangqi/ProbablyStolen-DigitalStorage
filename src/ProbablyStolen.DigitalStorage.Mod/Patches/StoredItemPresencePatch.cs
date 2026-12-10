using System;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Leaves items stored in a network out of <c>PlayerStore.FindAllItem</c>, which the nightly cycle, hoppers, fridges,
/// alarms, current converters and ownership checks use to find the player's items. See
/// <see cref="StoredItemPresence"/>.
/// </summary>
internal static class StoredItemPresencePatch
{
    internal static GamePatchGroup Group() => new(GameFeature.StoredPresence, GamePatchTier.Integrity,
        new GamePatch("PlayerStore.FindAllItem", () => AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.FindAllItem),
                new[] { typeof(bool) }),
            prefix: AccessTools.Method(typeof(StoredItemPresencePatch), nameof(Prefix)),
            postfix: AccessTools.Method(typeof(StoredItemPresencePatch), nameof(Postfix))));

    [HarmonyPriority(Priority.First)]
    private static void Prefix(PlayerStore __instance, bool isOwn, out object? __state) =>
        __state = StoredItemPresence.BeginPlayerScan(__instance, isOwn);

    // The night settlement's own walk hands the items it leaves out to the settlement.
    private static void Postfix(List<GameItem> __result, object? __state) =>
        StoredItemPresence.FilterPlayerItems(__result, NightSettlementHooks.LeftOutCollector(), __state);
}
