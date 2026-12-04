using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class HopperInterfaceExportPatch
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.HopperInterfaceExport, GamePatchTier.Enhancement,
        new GamePatch("HopperHelper.RunAndRecord",
            () => AccessTools.DeclaredMethod(typeof(HopperHelper), nameof(HopperHelper.RunAndRecord), new[] { typeof(GameItem) })
                is { IsStatic: true, ReturnType: var result } target && result == typeof(int) ? target : null,
            prefix: AccessTools.Method(typeof(HopperInterfaceExportPatch), nameof(Prefix))))
        .Requires("HopperHelper.transferring", () =>
            typeof(HopperHelper).GetField("transferring", BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.NonPublic)
                is { IsPrivate: true, IsInitOnly: false, FieldType: var type } && type == typeof(bool));

    private static bool Prefix(GameItem intake, ref bool ___transferring, ref int __result)
    {
        if (!HopperInterfaceRoutes.TryRun(intake, ref ___transferring, out var moved)) return true;
        __result = moved;
        return false;
    }
}
