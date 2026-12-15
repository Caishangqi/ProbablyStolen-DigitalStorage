using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>Wakes linked buses when SetUnitCount changes a live stack without a native inventory callback.</summary>
internal static class BusUnitCountPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.BusUnitCountChanges, GamePatchTier.Enhancement,
        new GamePatch("GameItem.SetUnitCount",
            () => AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.SetUnitCount), new[] { typeof(int) }) is
                { IsStatic: false, IsGenericMethod: false, ReturnType: var type } method && type == typeof(GameItem) ? method : null,
            prefix: AccessTools.Method(typeof(BusUnitCountPatch), nameof(Prefix)),
            postfix: AccessTools.Method(typeof(BusUnitCountPatch), nameof(Postfix))));

    internal static void Prefix(GameItem __instance, out IOBusHooks.UnitCountChange __state) =>
        __state = IOBusHooks.BeforeSetUnitCount(__instance);

    internal static void Postfix(GameItem __instance, IOBusHooks.UnitCountChange __state, bool __runOriginal)
    {
        if (__runOriginal) IOBusHooks.AfterSetUnitCount(__instance, __state);
    }
}
