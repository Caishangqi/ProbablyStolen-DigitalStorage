using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.CustomerStocking;

internal sealed class StockingTargets
{
    internal const string ModId = "customerstocking";
    internal static readonly string[] VerifiedVersions = { "1.6.4" };

    private StockingTargets(MethodInfo run, MethodInfo scan, MethodInfo place, MethodInfo restore)
    {
        Run = run;
        Scan = scan;
        Place = place;
        Restore = restore;
    }

    internal MethodInfo Run { get; }

    internal MethodInfo Scan { get; }

    internal MethodInfo Place { get; }

    internal MethodInfo Restore { get; }

    internal static StockingTargets? Resolve(out string failure) =>
        Resolve(AccessTools.GetDeclaredMethods(AccessTools.TypeByName("CustomerStocking.AutoStocker")), out failure);

    internal static StockingTargets? Resolve(IReadOnlyList<MethodInfo> methods, out string failure)
    {
        failure = "stocking_run_signature_mismatch";
        var runAsync = Find(methods, "RunAsync", typeof(IEnumerator), typeof(Action<string>));
        if (runAsync == null || IteratorBody(runAsync) is not { } runBody) return null;

        failure = "stocking_scan_signature_mismatch";
        var scan = Find(methods, "BuildPlan");
        if (scan?.DeclaringType == null || scan.ReturnType.DeclaringType != scan.DeclaringType ||
            scan.ReturnType.Name != "StockingPlan" || scan.ReturnType.IsValueType ||
            scan.ReturnType.ContainsGenericParameters) return null;

        failure = "stocking_place_signature_mismatch";
        var execute = Find(methods, "ExecutePlan", typeof(IEnumerator), scan.ReturnType);
        if (execute == null || IteratorBody(execute) is not { } place) return null;

        failure = "stocking_rollback_signature_mismatch";
        var restore = Find(methods, "RestoreBackCountDelta", typeof(bool), typeof(EmporiumEntry),
            typeof(GameInventory), typeof(GridShape), typeof(int), typeof(Dictionary<GameItem, int>));
        if (restore == null) return null;

        // The outer iterator owns the scan and the entire placement run, including rollback and deferred refreshes.
        failure = "stocking_run_call_chain_mismatch";
        var runCalls = PatchProcessor.GetOriginalInstructions(runBody);
        if (!CallsOnce(runCalls, scan) || !CallsOnce(runCalls, execute) || runCalls.Count(AdvancesIterator) != 1) return null;

        var placeCalls = PatchProcessor.GetOriginalInstructions(place);
        failure = "stocking_transfer_mismatch";
        if (placeCalls.Count(StockingPatches.IsTransferCall) != 1) return null;
        failure = "stocking_rollback_call_chain_mismatch";
        if (!CallsOnce(placeCalls, restore)) return null;
        failure = "stocking_rollback_transfer_mismatch";
        if (PatchProcessor.GetOriginalInstructions(restore).Count(StockingPatches.IsTransferCall) != 1) return null;

        failure = string.Empty;
        return new StockingTargets(runBody, scan, place, restore);
    }

    private static MethodInfo? IteratorBody(MethodInfo iterator) =>
        AccessTools.EnumeratorMoveNext(iterator) is MethodInfo { IsStatic: false, IsGenericMethod: false } body &&
        body.ReturnType == typeof(bool) && body.GetParameters().Length == 0 ? body : null;

    private static bool AdvancesIterator(CodeInstruction code) =>
        code.opcode == OpCodes.Callvirt && code.operand is MethodInfo method && method.DeclaringType == typeof(IEnumerator) &&
        method.Name == nameof(IEnumerator.MoveNext);

    private static bool CallsOnce(IEnumerable<CodeInstruction> codes, MethodInfo target) =>
        codes.Count(code => code.Calls(target)) == 1;

    private static MethodInfo? Find(IEnumerable<MethodInfo> methods, string name, Type? returns = null, params Type[] parameters)
    {
        MethodInfo? found = null;
        foreach (var method in methods)
        {
            if (method.Name != name || !method.IsStatic || method.IsGenericMethod ||
                (returns != null && method.ReturnType != returns) ||
                !method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters)) continue;
            if (found != null) return null;
            found = method;
        }
        return found;
    }
}
