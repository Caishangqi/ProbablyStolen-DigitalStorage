using System;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>The game's own scan scopes and the nightly changes frozen items still go through.</summary>
internal static class BuiltinStoredItemCycle
{
    private const string Owner = "digital_storage";

    /// <summary>
    /// Game methods that run outside the night pass, or inside it with another purpose, and scan the store's items.
    /// Each lookup names its type and member literally, so the game's mod scanner can read the target.
    /// </summary>
    internal static IReadOnlyList<(string Id, StoredScanScope Scope)> NativeScopes { get; } = new (string, StoredScanScope)[]
    {
        // Other mods may run hopper windows outside the night pass.
        ("hopper_run_window", new StoredScanScope("HopperHelper.RunWindow",
            () => AccessTools.Method(typeof(HopperHelper), "RunWindow", new[] { typeof(int) }), StoredScanKind.Simulation)),
        ("hopper_find_outlet", new StoredScanScope("HopperHelper.FindOutlet",
            () => AccessTools.Method(typeof(HopperHelper), "FindOutlet", new[] { typeof(GameItem) }), StoredScanKind.Simulation)),
        ("hopper_find_intakes", new StoredScanScope("HopperHelper.FindIntakesOf",
            () => AccessTools.Method(typeof(HopperHelper), "FindIntakesOf", new[] { typeof(GameItem) }), StoredScanKind.Simulation)),
        ("alarm_find", new StoredScanScope("MachineAlarm.FindAlarmeItem",
            () => AccessTools.Method(typeof(MachineAlarm), "FindAlarmeItem", Type.EmptyTypes), StoredScanKind.Simulation)),
        ("converter_service_cost", new StoredScanScope("CurrentConverterHelper.UpdateServiceCost",
            () => AccessTools.Method(typeof(CurrentConverterHelper), "UpdateServiceCost", new[] { typeof(StoreService) }),
            StoredScanKind.Simulation)),
        ("storage_coordinator_items", new StoredScanScope("MachineStorageCoordinator.OwnedItemsById",
            () => AccessTools.Method(typeof(MachineStorageCoordinator), "OwnedItemsById", Type.EmptyTypes), StoredScanKind.Simulation)),
        ("reactor_find", new StoredScanScope("ReactorHelper.FindReactors",
            () => AccessTools.Method(typeof(ReactorHelper), "FindReactors", Type.EmptyTypes), StoredScanKind.Simulation)),
        ("moisture_farm_count", new StoredScanScope("MachineMoistureFarm.CountRunningFarms",
            () => AccessTools.Method(typeof(MachineMoistureFarm), "CountRunningFarms", Type.EmptyTypes), StoredScanKind.Simulation)),
        // Other mods add item bonuses to the store's attractiveness in postfixes on this method.
        ("store_attractiveness", new StoredScanScope("PlayerStore.GetCurrentStoreAttractiveness",
            () => AccessTools.Method(typeof(PlayerStore), "GetCurrentStoreAttractiveness", Type.EmptyTypes), StoredScanKind.Simulation)),
        // The debug panel's machine-only night runs the night's item callbacks in the daytime.
        ("debug_skip_night_machine", new StoredScanScope("DebugPanel.SkipNightMachine",
            () => AccessTools.Method(typeof(DebugPanel), "SkipNightMachine", Type.EmptyTypes), StoredScanKind.Simulation)),
        // The advanced turbo booster runs one machine's night callbacks in the daytime.
        ("turbo_booster_boost", new StoredScanScope("MachineTurboBoosterAdv.BoostMachine",
            () => AccessTools.Method(typeof(MachineTurboBoosterAdv), "BoostMachine", new[] { typeof(GameItem) }), StoredScanKind.Simulation)),
        // An armed bomb put into storage is still disarmed at night, as the game does wherever the bomb lies.
        ("lou_bomb_night", new StoredScanScope("LouBombHelper.OnNight",
            () => AccessTools.Method(typeof(LouBombHelper), "OnNight", Type.EmptyTypes), StoredScanKind.Presence))
    };

    internal static void Register(RegistryRegistration registries)
    {
        var scopes = DeferredRegister<StoredScanScope>.Create(registries, DigitalStorageRegistries.StoredScanScope, Owner);
        foreach (var (id, scope) in NativeScopes) scopes.Register(id, () => scope);
        // Stored stolen goods keep cooling down each night, as the game's main item pass does for loose ones.
        DeferredRegister<StoredCycleAction>.Create(registries, DigitalStorageRegistries.StoredCycleAction, Owner)
            .Register("stolen_heat", () => new StoredCycleAction(StoredCyclePhase.Main, StolenHelper.UpdateStolenItem));
    }
}
