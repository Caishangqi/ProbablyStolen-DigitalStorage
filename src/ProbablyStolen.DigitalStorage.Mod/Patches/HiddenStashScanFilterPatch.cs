using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Leaves items in frozen cells out of the hidden stash items that the night pass adds to its store scans. The list is
/// filtered where it is read, because builds without the stash lack the type that returns it.
/// </summary>
internal static class HiddenStashScanFilterPatch
{
    internal static GamePatchGroup? Group() => !StoredScans.HasHiddenStash ? null
        : new GamePatchGroup(GameFeature.HiddenStashScanFilter, GamePatchTier.Core,
            new GamePatch("PlayerStore.FindAllNightItems",
                () => AccessTools.Method(typeof(PlayerStore), "FindAllNightItems", Type.EmptyTypes), transpiler: Transpiler()),
            new GamePatch("MachineFridge.ColdPassItems",
                () => AccessTools.Method(typeof(MachineFridge), "ColdPassItems", Type.EmptyTypes), transpiler: Transpiler()),
            new GamePatch("ChemicalHelper.RunNightlyChemicalSimulation",
                () => AccessTools.Method(typeof(ChemicalHelper), "RunNightlyChemicalSimulation", Type.EmptyTypes),
                transpiler: Transpiler()),
            new GamePatch("UseCountHelper.OnNight",
                () => AccessTools.Method(typeof(UseCountHelper), "OnNight", Type.EmptyTypes), transpiler: Transpiler()));

    private static MethodInfo Transpiler() => AccessTools.Method(typeof(HiddenStashScanFilterPatch), nameof(FilterParkedItems));

    internal static IEnumerable<CodeInstruction> FilterParkedItems(IEnumerable<CodeInstruction> instructions)
    {
        var filter = AccessTools.Method(typeof(HiddenStashScanFilterPatch), nameof(Filter));
        var code = instructions.ToList();
        var call = code.FindIndex(instruction => instruction.operand is MethodInfo { Name: "GetParkedItems" });
        if (call < 0) throw new InvalidOperationException("Expected a read of the parked items in the native night method.");
        code.Insert(call + 1, new CodeInstruction(OpCodes.Call, filter));
        return code;
    }

    private static List<GameItem> Filter(List<GameItem> parked)
    {
        StoredItemVisibility.FilterScan(parked);
        return parked;
    }
}
