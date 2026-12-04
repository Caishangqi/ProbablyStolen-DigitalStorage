using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class HopperInterfaceExportPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.HopperInterfaceExport, GamePatchTier.Core,
        new GamePatch("HopperHelper.RunAndRecord",
            () => AccessTools.DeclaredMethod(typeof(HopperHelper), nameof(HopperHelper.RunAndRecord), new[] { typeof(GameItem) }),
            prefix: AccessTools.Method(typeof(HopperInterfaceExportPatch), nameof(Prefix))));

    private static bool Prefix(GameItem intake, ref bool ___transferring, ref int __result)
    {
        if (!HopperInterfaceRoutes.TryRun(intake, ref ___transferring, out var moved)) return true;
        __result = moved;
        return false;
    }
}
