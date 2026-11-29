using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Runs import buses at the end of the night. The store calls the last hopper window after every item's late cycle
/// callback, so items produced overnight are already in place; without this group buses still run on item events.
/// </summary>
internal static class ImportBusNightWindowPatch
{
    // The store's nightly sequence calls windows 1, 2 and 3; the third is the last one before morning.
    private const int LastWindow = 3;

    internal static GamePatchGroup Group() => new(GameFeature.ImportBusNight, GamePatchTier.Enhancement,
        new GamePatch("HopperHelper.RunWindow",
            () => AccessTools.Method(typeof(HopperHelper), nameof(HopperHelper.RunWindow), new[] { typeof(int) }),
            postfix: AccessTools.Method(typeof(ImportBusNightWindowPatch), nameof(Postfix))));

    private static void Postfix(int window)
    {
        if (window == LastWindow) ImportBusHooks.OnNightWindow();
    }
}
