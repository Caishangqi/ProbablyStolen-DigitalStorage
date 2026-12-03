using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class HopperInterfaceExportPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.HopperInterfaceExport, GamePatchTier.Core,
        new GamePatch("HopperHelper.RunUnguarded",
            () => AccessTools.DeclaredMethod(typeof(HopperHelper), "RunUnguarded", new[] { typeof(GameItem) }),
            prefix: AccessTools.Method(typeof(HopperInterfaceExportPatch), nameof(Prefix))));

    private static bool Prefix(GameItem intake, ref (int moved, int stuck) __result)
    {
        if (!HopperInterfaceRoutes.TryExport(intake, out var moved)) return true;
        __result = (moved, 0);
        return false;
    }
}
