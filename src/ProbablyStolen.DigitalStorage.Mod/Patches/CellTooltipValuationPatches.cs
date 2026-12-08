using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class CellTooltipValuationPatches
{
    internal static GamePatchGroup Group() => new(GameFeature.CellTooltipValuation, GamePatchTier.Enhancement,
        new GamePatch("GameItemElement.GetTooltipBasic",
            () => AccessTools.Method(typeof(GameItemElement), "GetTooltipBasic", Type.EmptyTypes),
            transpiler: AccessTools.Method(typeof(CellTooltipValuationPatches), nameof(RouteTooltipPrices))),
        new GamePatch("MachineryPanel.CollectStorage",
            () => AccessTools.Method(typeof(MachineryPanel), nameof(MachineryPanel.CollectStorage), new[] { typeof(List<GraphNodeStorage>) }),
            prefix: AccessTools.Method(typeof(CellTooltipValuationPatches), nameof(CollectStorage))),
        new GamePatch("GameItem.GetCurrentChildValue",
            () => AccessTools.Method(typeof(GameItem), "GetCurrentChildValue", new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) }),
            transpiler: AccessTools.Method(typeof(CellTooltipValuationPatches), nameof(RouteChildWalk))));

    internal static IEnumerable<CodeInstruction> RouteTooltipPrices(IEnumerable<CodeInstruction> instructions)
    {
        var nativeCurrent = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetCurrentValue),
            new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(long) });
        var nativeBase = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetBaseValue), Type.EmptyTypes);
        var currentValue = AccessTools.Method(typeof(CellTooltipValuation), nameof(CellTooltipValuation.CurrentValue));
        var baseValue = AccessTools.Method(typeof(CellTooltipValuation), nameof(CellTooltipValuation.BaseValue));
        var code = instructions.ToList();
        var currentCalls = code.Where(instruction => instruction.Calls(nativeCurrent)).ToArray();
        var baseCall = code.SingleOrDefault(instruction => instruction.Calls(nativeBase));
        if (currentCalls.Length == 0 || baseCall == null)
            throw new InvalidOperationException("Expected current and base value reads in the native tooltip.");

        // The public build repeats the current-value call. Each wrapper scopes only its own price read.
        foreach (var call in currentCalls)
        {
            call.opcode = OpCodes.Call;
            call.operand = currentValue;
        }
        baseCall.opcode = OpCodes.Call;
        baseCall.operand = baseValue;
        return code;
    }

    internal static bool CollectStorage(MachineryPanel __instance) => CellTooltipValuation.ShouldCollectPanel(__instance.role);

    internal static IEnumerable<CodeInstruction> RouteChildWalk(IEnumerable<CodeInstruction> instructions)
    {
        var native = AccessTools.Method(typeof(GameItem), nameof(GameItem.FindAllChildItems), Type.EmptyTypes);
        var replacement = AccessTools.Method(typeof(CellTooltipValuation), nameof(CellTooltipValuation.FindChildren));
        var code = instructions.ToList();
        var childWalk = code.SingleOrDefault(instruction => instruction.Calls(native));
        if (childWalk == null) throw new InvalidOperationException("Expected one child walk in the native valuation method.");

        // Both calls consume the same item reference and return the native list of children.
        childWalk.opcode = OpCodes.Call;
        childWalk.operand = replacement;
        return code;
    }
}
