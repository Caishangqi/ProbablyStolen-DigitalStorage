using System;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Marks the store's night pass and its hopper windows for <see cref="NightSettlementHooks"/>. Hopper windows run
/// outside the night pass (turbo boosters, the debug panel) settle nothing.
/// </summary>
internal static class NightSettlementPatches
{
    internal static GamePatchGroup Group() => new(GameFeature.StoredNightSettlement, GamePatchTier.Enhancement,
        new GamePatch("PlayerStore.EndNight",
            () => AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.EndNight), Type.EmptyTypes),
            prefix: Method(nameof(NightBegin)), finalizer: Method(nameof(NightEnd))),
        new GamePatch("HopperHelper.RunWindow",
            () => AccessTools.Method(typeof(HopperHelper), nameof(HopperHelper.RunWindow), new[] { typeof(int) }),
            prefix: Method(nameof(WindowStarting))));

    private static System.Reflection.MethodInfo Method(string name) => AccessTools.Method(typeof(NightSettlementPatches), name);

    private static void NightBegin() => NightSettlementHooks.OnNightBegin();

    private static Exception? NightEnd(Exception? __exception)
    {
        NightSettlementHooks.OnNightEnd();
        return __exception;
    }

    private static void WindowStarting(int window) => NightSettlementHooks.OnWindowStarting(window);
}
