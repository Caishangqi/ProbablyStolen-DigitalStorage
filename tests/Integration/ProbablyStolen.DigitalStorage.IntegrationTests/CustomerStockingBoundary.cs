using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace CustomerStocking;

internal static class IncompatibleAutoStocker
{
    internal static int RunAsync(Action<string> callback) => throw new NotSupportedException();
}

internal static class AutoStocker
{
    private sealed class StockingPlan { }

    internal static IEnumerator RunAsync(Action<string> callback) { yield break; }

    private static StockingPlan BuildPlan() => throw new NotSupportedException();

    private static IEnumerator ExecutePlan(StockingPlan plan) { yield break; }

    private static bool RestoreBackCountDelta(EmporiumEntry entry, GameInventory originalInventory, GridShape shape,
        int moved, Dictionary<GameItem, int> counts) => throw new NotSupportedException();

    internal static List<CodeInstruction> Read(MethodBase method)
    {
        var type = typeof(AutoStocker);
        var run = AccessTools.Method(type, nameof(RunAsync));
        var execute = AccessTools.Method(type, nameof(ExecutePlan));
        var restore = AccessTools.Method(type, nameof(RestoreBackCountDelta));
        var transfer = AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll));
        if (method == AccessTools.EnumeratorMoveNext(run))
            return new()
            {
                new(OpCodes.Call, AccessTools.Method(type, nameof(BuildPlan))),
                new(OpCodes.Call, execute),
                new(OpCodes.Callvirt, AccessTools.Method(typeof(IEnumerator), nameof(IEnumerator.MoveNext)))
            };
        if (method == AccessTools.EnumeratorMoveNext(execute))
            return new() { new(OpCodes.Call, transfer), new(OpCodes.Call, restore) };
        if (method == restore) return new() { new(OpCodes.Call, transfer) };
        return new();
    }
}
