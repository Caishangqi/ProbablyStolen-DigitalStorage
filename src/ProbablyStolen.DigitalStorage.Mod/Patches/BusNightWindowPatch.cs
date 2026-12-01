using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Runs buses at the native hopper windows of the night. The store calls all windows in one synchronous pass, so each
/// window sees the items left by the native callbacks before it; without this group buses still run on item events.
/// </summary>
internal static class BusNightWindowPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.BusNightWindow, GamePatchTier.Enhancement,
        new GamePatch("HopperHelper.RunWindow",
            () => AccessTools.Method(typeof(HopperHelper), nameof(HopperHelper.RunWindow), new[] { typeof(int) }),
            postfix: AccessTools.Method(typeof(BusNightWindowPatch), nameof(Postfix))));

    private static void Postfix(int window) => IOBusHooks.OnNightWindow(window);
}
