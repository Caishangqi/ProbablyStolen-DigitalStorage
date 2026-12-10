using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Posts the start and end of each native hopper window. The store calls all windows in one synchronous pass, so each
/// window sees the items left by the native callbacks before it. Without this group buses still run on item events
/// and nightly stored item changes do not run.
/// </summary>
internal static class HopperWindowEventsPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.HopperWindowEvents, GamePatchTier.Enhancement,
        new GamePatch("HopperHelper.RunWindow",
            () => AccessTools.Method(typeof(HopperHelper), nameof(HopperHelper.RunWindow), new[] { typeof(int) }),
            prefix: AccessTools.Method(typeof(HopperWindowEventsPatch), nameof(Prefix)),
            postfix: AccessTools.Method(typeof(HopperWindowEventsPatch), nameof(Postfix))));

    private static void Prefix(int window) => NightPassHooks.OnWindowStarting(window);

    private static void Postfix(int window) => NightPassHooks.OnWindowFinished(window);
}
