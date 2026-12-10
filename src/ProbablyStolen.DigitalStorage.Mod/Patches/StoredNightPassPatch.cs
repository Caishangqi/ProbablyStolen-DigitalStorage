using System;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Runs the store's night pass as a simulation, so its item passes leave frozen stored items alone, and marks it for
/// <see cref="NightPassHooks"/>.
/// </summary>
internal static class StoredNightPassPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.StoredNightPass, GamePatchTier.Integrity,
        new GamePatch("PlayerStore.EndNight",
            () => AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.EndNight), Type.EmptyTypes),
            prefix: AccessTools.Method(typeof(StoredNightPassPatch), nameof(Prefix)),
            finalizer: AccessTools.Method(typeof(StoredNightPassPatch), nameof(Finalizer))));

    [HarmonyPriority(Priority.First)]
    private static void Prefix(out IDisposable __state)
    {
        __state = StoredScan.Simulation();
        NightPassHooks.OnNightBegin();
    }

    private static Exception? Finalizer(IDisposable? __state, Exception? __exception)
    {
        try { NightPassHooks.OnNightEnd(); }
        finally { __state?.Dispose(); }
        return __exception;
    }
}
