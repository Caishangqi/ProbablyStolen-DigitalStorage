using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.CustomerStocking;

/// <summary>
/// Patch methods the integration host applies to Customer Stocking. They are plain static methods, never
/// <c>[HarmonyPatch]</c> attributes: the loader runs <c>PatchAll</c> only on the IMod assembly, and an attribute naming
/// an absent mod would break loading.
/// </summary>
public static class StockingPatches
{
    private static readonly MethodInfo? Original = AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll),
        new[] { typeof(GraphNodeStorage), typeof(GameItem), typeof(int) });
    private static readonly MethodInfo Replacement = AccessTools.Method(typeof(StockingBridge), nameof(StockingBridge.TryAcceptAll));
    private static readonly Dictionary<MethodBase, int> Rewritten = new();

    /// <summary>Opens a transfer batch when the stocking iterator starts executing.</summary>
    public static void RunPrefix(object __instance) => StockingBridge.StartRun(__instance);
    /// <summary>Closes only the batch owned by the iterator that finished or threw.</summary>
    public static Exception? RunFinalizer(object __instance, bool __result, Exception? __exception)
    {
        if (!__result || __exception != null) StockingBridge.EndRun(__instance);
        return __exception;
    }

    /// <summary>Lets the candidate scan see online network goods, for this synchronous call only.</summary>
    public static void ScanPrefix(out IDisposable? __state) => __state = StockingBridge.OpenScan();

    /// <summary>Closes the scan scope whether the scan returned or threw, and keeps Customer Stocking's own exception.</summary>
    public static Exception? ScanFinalizer(Exception? __exception, IDisposable? __state)
    {
        StockingBridge.CloseScan(__state);
        return __exception;
    }

    /// <summary>Points every <see cref="GraphUtils.TryAcceptAll"/> call of the patched method at the bridge.</summary>
    public static IEnumerable<CodeInstruction> RedirectTransfers(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var count = 0;
        foreach (var instruction in instructions)
        {
            if (IsTransferCall(instruction))
            {
                instruction.operand = Replacement;
                count++;
            }

            yield return instruction;
        }

        Rewritten[original] = count;
    }

    internal static bool IsTransferCall(CodeInstruction instruction) =>
        Original is { IsStatic: true, IsGenericMethod: false } && Original.ReturnType == typeof(int) && instruction.Calls(Original);

    internal static Func<string?> TransferChecks(MethodBase place, MethodBase restore)
    {
        // A previous application must not count as a rewrite of the current patch set.
        Rewritten.Remove(place);
        Rewritten.Remove(restore);
        return () => RewrittenIn(place) != 1 ? "stocking_transfer_mismatch" :
            RewrittenIn(restore) != 1 ? "stocking_rollback_transfer_mismatch" : null;
    }

    private static int RewrittenIn(MethodBase method) => Rewritten.TryGetValue(method, out var count) ? count : 0;

    internal static MethodInfo RunPrefixMethod => AccessTools.Method(typeof(StockingPatches), nameof(RunPrefix));

    internal static MethodInfo RunFinalizerMethod => AccessTools.Method(typeof(StockingPatches), nameof(RunFinalizer));

    internal static MethodInfo ScanPrefixMethod => AccessTools.Method(typeof(StockingPatches), nameof(ScanPrefix));

    internal static MethodInfo ScanFinalizerMethod => AccessTools.Method(typeof(StockingPatches), nameof(ScanFinalizer));

    internal static MethodInfo RedirectTransfersMethod => AccessTools.Method(typeof(StockingPatches), nameof(RedirectTransfers));
}
