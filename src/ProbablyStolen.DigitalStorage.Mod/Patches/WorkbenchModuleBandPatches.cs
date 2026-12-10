using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class WorkbenchModuleBandPatches
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.WorkbenchModuleBand, GamePatchTier.Enhancement,
        new GamePatch("ItemMultiSelectHandler.OnEventPress", () => AccessTools.Method(typeof(ItemMultiSelectHandler),
                "OnEventPress", new[] { typeof(ISet<KeyCode>) }),
            prefix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(BeginPress))),
        new GamePatch("ItemMultiSelectHandler.OnEventMouseMove", () => AccessTools.Method(typeof(ItemMultiSelectHandler),
                "OnEventMouseMove", new[] { typeof(Vector3), typeof(Vector3) }),
            prefix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(CancelInvalid))),
        new GamePatch("ItemMultiSelectHandler.OnEventUpdate", () => AccessTools.Method(typeof(ItemMultiSelectHandler),
                "OnEventUpdate", Type.EmptyTypes),
            prefix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(CancelInvalid))),
        new GamePatch("ItemMultiSelectHandler.OnEventRelease", () => AccessTools.Method(typeof(ItemMultiSelectHandler),
                "OnEventRelease", new[] { typeof(ISet<KeyCode>) }),
            prefix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(CancelInvalid)),
            postfix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(EndPress))),
        new GamePatch("ItemMultiSelectHandler.OnEventReset", () => AccessTools.Method(typeof(ItemMultiSelectHandler), "OnEventReset", Type.EmptyTypes),
            postfix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(ClearScope))),
        new GamePatch("ItemMultiSelectHandler.IsPointerOverDragSurface", () => AccessTools.Method(typeof(ItemMultiSelectHandler),
                "IsPointerOverDragSurface", new[] { typeof(Vector2) }),
            postfix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(TrackPress))),
        CandidatePatch())
        .Requires("one native window/grid/inventory-list band rule", () =>
            (WorkbenchModuleBand.HasWindowBand ? 1 : 0) + (WorkbenchModuleBand.HasGridBand ? 1 : 0) +
            (WorkbenchModuleBand.HasInventoryListBand ? 1 : 0) == 1);

    private static GamePatch CandidatePatch() => WorkbenchModuleBand.HasInventoryListBand
        ? new GamePatch("ItemMultiSelectHandler.CollectBandInventories",
            () => AccessTools.Method(typeof(ItemMultiSelectHandler), "CollectBandInventories", Type.EmptyTypes),
            postfix: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(AddVisibleBays)))
        : new GamePatch("ItemMultiSelectHandler workbench candidate scan", ResolveCandidateScan,
            transpiler: AccessTools.Method(typeof(WorkbenchModuleBandPatches), nameof(AddCandidates)));

    private static void AddVisibleBays(List<GameInventory> ___bandInventories) => WorkbenchModuleBand.AddVisibleBays(___bandInventories);

    private static MethodBase? ResolveCandidateScan() => WorkbenchModuleBand.HasWindowBand
        ? AccessTools.Method(typeof(ItemMultiSelectHandler), "ComputeBandItems", new[] { typeof(Rect) })
        : AccessTools.Method(typeof(ItemMultiSelectHandler), "FindFirstGridTouched", new[] { typeof(Rect), typeof(Vector2) });

    private static void BeginPress(ItemMultiSelectHandler __instance, ISet<KeyCode> keysPressed)
    {
        if (keysPressed.Contains(__instance.key)) ClearScope();
    }

    private static void EndPress(ItemMultiSelectHandler __instance, ISet<KeyCode> keysReleased)
    {
        if (keysReleased.Contains(__instance.key)) ClearScope();
    }

    private static void ClearScope() => WorkbenchModuleBand.Clear();

    private static void CancelInvalid() => WorkbenchModuleBand.CancelInvalid();

    private static void TrackPress(Vector2 screenPosition, bool __result) => WorkbenchModuleBand.TrackPress(screenPosition, __result);

    internal static IEnumerable<CodeInstruction> AddCandidates(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var window = WorkbenchModuleBand.HasWindowBand;
        var type = window ? typeof(GameItem) : typeof(GameInventory);
        var name = window ? nameof(WorkbenchModuleBand.WindowItems) : nameof(WorkbenchModuleBand.WindowGrids);
        var append = AccessTools.Method(typeof(WorkbenchModuleBand), name);
        var scans = code.Select((instruction, index) => (instruction, index)).Where(pair =>
            pair.instruction.operand is MethodInfo method && method.DeclaringType == typeof(GraphUtils) &&
            method.Name == nameof(GraphUtils.FindChildrenType) && method.IsGenericMethod &&
            method.GetGenericArguments()[0] == type).Select(pair => pair.index).ToArray();
        if (scans.Length != (window ? 2 : 1)) throw new InvalidOperationException("Unexpected native band candidate scan.");
        var scan = scans[0];
        if (scan < 3 || code[scan - 2].opcode != OpCodes.Ldnull || code[scan - 1].opcode != OpCodes.Ldnull ||
            !code[scan - 3].opcode.Name.StartsWith("ldloc", StringComparison.Ordinal) || code[scan - 3].blocks.Count != 0)
            throw new InvalidOperationException("Unexpected native band window load.");
        var load = new CodeInstruction(code[scan - 3].opcode, code[scan - 3].operand);
        // Public's graph-root local is typed as GraphNodeStorage; the game filled it from bandWindow.
        code.InsertRange(scan + 1, new[] { load, new CodeInstruction(OpCodes.Isinst, typeof(PixelWindow)), new CodeInstruction(OpCodes.Call, append) });
        return code;
    }
}
