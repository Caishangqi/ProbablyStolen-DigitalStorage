using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Notifies the import bus target registry when saved item trees finish decoding or new native inventories are
/// constructed, so asynchronously restored third-party targets reconnect without polling timers.
/// </summary>
internal static class BusTargetDiscoveryPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.BusTargetDiscovery, GamePatchTier.Enhancement,
        new GamePatch("SaveManager.DecodeNodes",
            () => AccessTools.Method(typeof(SaveManager), nameof(SaveManager.DecodeNodes),
                new[] { typeof(List<SaveItemNode>) }),
            postfix: AccessTools.Method(typeof(BusTargetDiscoveryPatch), nameof(DecodeNodesPostfix))),
        new GamePatch("TreeNodeRender.Instantiate",
            () => AccessTools.Method(typeof(TreeNodeRender), nameof(TreeNodeRender.Instantiate),
                new[] { typeof(PixelElement), typeof(string) }),
            postfix: AccessTools.Method(typeof(BusTargetDiscoveryPatch), nameof(InstantiateElementPostfix))));

    private static void DecodeNodesPostfix(GameItem? __result)
    {
        if (__result != null) ImportBusHooks.OnItemTreeDecoded(__result);
    }

    private static void InstantiateElementPostfix(PixelElement? element)
    {
        if (element is GameGridInventory or GameSlotInventory)
            ImportBusHooks.OnInventoryCreated((GameInventory)element);
    }
}
