using System;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Energy;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Marks each time the game prices Current Converter service, and the store's night pass, so each
/// network settles its standby draw once per night. Turbo boosters and the debug panel call machine cycle callbacks
/// outside this pass; those calls do not settle.
/// </summary>
internal static class EnergyNightCyclePatch
{
    internal static GamePatchGroup Group() => new(GameFeature.EnergyNightCycle, GamePatchTier.Core,
        new GamePatch("CurrentConverterHelper.UpdateServiceCost",
            () => AccessTools.Method(typeof(CurrentConverterHelper), nameof(CurrentConverterHelper.UpdateServiceCost),
                new[] { typeof(StoreService) }),
            prefix: AccessTools.Method(typeof(EnergyNightCyclePatch), nameof(PricingPrefix))),
        new GamePatch("PlayerStore.EndNight",
            () => AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.EndNight), Type.EmptyTypes),
            prefix: AccessTools.Method(typeof(EnergyNightCyclePatch), nameof(Prefix)),
            finalizer: AccessTools.Method(typeof(EnergyNightCyclePatch), nameof(Finalizer))));

    private static void PricingPrefix() => EnergyCycleHooks.OnServicePricing();

    private static void Prefix() => EnergyCycleHooks.OnNightBegin();

    private static Exception? Finalizer(Exception? __exception)
    {
        EnergyCycleHooks.OnNightEnd();
        return __exception;
    }
}
