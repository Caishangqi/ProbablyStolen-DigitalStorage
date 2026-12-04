using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class HopperInterfaceExportPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.HopperInterfaceExport, GamePatchTier.Core,
        new GamePatch("HopperHelper.RunAndRecord",
            () => AccessTools.DeclaredMethod(typeof(HopperHelper), nameof(HopperHelper.RunAndRecord), new[] { typeof(GameItem) }),
            prefix: AccessTools.Method(typeof(HopperInterfaceExportPatch), nameof(Prefix))),
        new GamePatch("GameItem.TryFindOneValidInventorySlot",
            () => AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.TryFindOneValidInventorySlot), new[] { typeof(GameItem) }),
            prefix: AccessTools.Method(typeof(HopperInterfaceExportPatch), nameof(SearchContainer))));

    private static bool SearchContainer(GameItem __instance, GameItem item, ref SlotMarker? __result)
    {
        if (HopperInterfaceRoutes.CanSearchContainer(__instance, item)) return true;
        __result = null;
        return false;
    }

    private static bool Prefix(GameItem intake, ref bool ___transferring, ref int __result)
    {
        if (!HopperInterfaceRoutes.TryRun(intake, ref ___transferring, out var moved)) return true;
        __result = moved;
        return false;
    }
}
