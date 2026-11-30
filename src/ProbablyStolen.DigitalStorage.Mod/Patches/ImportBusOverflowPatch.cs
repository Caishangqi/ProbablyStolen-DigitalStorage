using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class ImportBusOverflowPatch
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.ImportBusOverflow, GamePatchTier.Enhancement,
        new GamePatch("HopperHelper.TryRouteOverflow",
            () => AccessTools.DeclaredMethod(typeof(HopperHelper), "TryRouteOverflow", new[] { typeof(GameInventory), typeof(GameItem) })
                is { IsStatic: true, ReturnType: var result } target && result == typeof(bool) ? target : null,
            prefix: AccessTools.Method(typeof(ImportBusOverflowPatch), nameof(Prefix)),
            postfix: AccessTools.Method(typeof(ImportBusOverflowPatch), nameof(Postfix))))
        .Requires("HopperHelper.transferring", () =>
            typeof(HopperHelper).GetField("transferring", BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.NonPublic)
                is { IsPrivate: true, FieldType: var type } && type == typeof(bool));

    private static void Prefix(bool ___transferring, out bool __state) => __state = ___transferring;

    private static void Postfix(GameInventory grid, GameItem item, bool __runOriginal, bool __state, ref bool __result) =>
        __result = ImportBusHooks.AfterNativeOverflow(grid, item, __runOriginal, __state, __result);
}
