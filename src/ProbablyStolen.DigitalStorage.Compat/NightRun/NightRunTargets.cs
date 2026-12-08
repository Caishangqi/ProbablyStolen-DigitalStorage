using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

internal sealed class NightRunTargets
{
    private static List<MethodInfo> HomeReturnMethods() => AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.HomeReturn"));
    private static List<MethodInfo> StoreShelfMethods() => AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.StoreShelf"));
    private static List<MethodInfo> GameBridgeMethods() => AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.GameBridge"));
    private static List<MethodInfo> RunSessionMethods() => AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.RunSession"));

    internal static MethodInfo? SendToStoreTarget() => FindSendToStore(HomeReturnMethods());

    internal static MethodInfo? NoteNameTarget(Type kind) => FindNoteName(HomeReturnMethods(), kind);

    internal MethodInfo InMain { get; }
    internal MethodInfo Remember { get; }
    internal MethodInfo Forget { get; }
    internal MethodInfo EndTrip { get; }
    internal MethodInfo Clear { get; }
    internal MethodInfo TryOrigin { get; }
    internal MethodInfo TryPlaceAt { get; }
    internal MethodInfo Restore { get; }
    internal MethodInfo Sweep { get; }
    internal MethodInfo ReturnStrays { get; }
    internal MethodInfo InContainerGrid { get; }
    internal MethodInfo SendToStore { get; }
    internal MethodInfo NoteName { get; }
    internal object Lost { get; }

    private NightRunTargets(MethodInfo inMain, MethodInfo remember, MethodInfo forget, MethodInfo endTrip, MethodInfo clear,
        MethodInfo tryOrigin, MethodInfo tryPlaceAt, MethodInfo restore, MethodInfo sweep, MethodInfo returnStrays,
        MethodInfo inContainerGrid, MethodInfo sendToStore, MethodInfo noteName, object lost)
    {
        InMain = inMain;
        Remember = remember;
        Forget = forget;
        EndTrip = endTrip;
        Clear = clear;
        TryOrigin = tryOrigin;
        TryPlaceAt = tryPlaceAt;
        Restore = restore;
        Sweep = sweep;
        ReturnStrays = returnStrays;
        InContainerGrid = inContainerGrid;
        SendToStore = sendToStore;
        NoteName = noteName;
        Lost = lost;
    }

    internal static NightRunTargets? Resolve(Func<MethodBase, IReadOnlyList<CodeInstruction>> read, out string failure)
    {
        failure = "nightrun_target_signature";
        var home = HomeReturnMethods();
        var shelf = StoreShelfMethods();
        var run = RunSessionMethods();
        var inMain = Find(shelf, "InMain", typeof(List<GameItem>), typeof(EmporiumEntry));
        var remember = Find(home, "Remember", typeof(void), typeof(GameItem));
        var forget = Find(home, "Forget", typeof(void), typeof(GameItem));
        var endTrip = Find(home, "EndTrip", typeof(void));
        var clear = Find(home, "Clear", typeof(void));
        var origin = Find(home, "TryOrigin", typeof(bool), typeof(GameItem), typeof(string).MakeByRefType());
        var place = Find(home, "TryPlaceAt", typeof(bool), typeof(GameItem), typeof(GameInventory), typeof(GridShape), typeof(int), typeof(string));
        var restore = Find(shelf, "Restore", typeof(string), typeof(GameItem));
        var sweep = Find(shelf, "SweepToStore", typeof(int), typeof(bool));
        var returnCarried = Find(home, "ReturnCarried", typeof(int));
        var returnStrays = Find(GameBridgeMethods(), "ReturnStrays", typeof(void), typeof(List<GameItem>));
        var inContainerGrid = Find(run, "InContainerGrid", typeof(bool), typeof(GameItem));
        var restoreGround = Find(run, "RestoreGround", typeof(string), typeof(int));
        var onlyGridsUp = Find(run, "OnlyGridsUp", typeof(bool), typeof(GameItem), typeof(GameItem));
        var openShelf = Find(shelf, "Open", typeof(bool), typeof(Action));
        var sendToStore = FindSendToStore(home);
        var noteName = sendToStore == null ? null : FindNoteName(home, sendToStore.ReturnType);
        var acceptAll = NightRunPatches.NativeAcceptAll;
        var acceptOnce = AccessTools.Method(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce), new[] { typeof(int) });
        if (inMain == null || remember == null || forget == null || endTrip == null || clear == null || origin == null ||
            place == null || restore == null || sweep == null || returnCarried == null || returnStrays == null ||
            inContainerGrid == null || restoreGround == null || onlyGridsUp == null || openShelf == null || sendToStore == null || noteName == null ||
            acceptAll == null || !acceptAll.IsStatic || acceptAll.ReturnType != typeof(int) || acceptOnce == null ||
            acceptOnce.IsStatic || acceptOnce.ReturnType != typeof(int)) return null;

        failure = "nightrun_lost_field";
        var lost = FindLost(sendToStore.ReturnType);
        if (lost == null) return null;

        failure = "nightrun_origin_calls";
        var originCodes = read(origin);
        var openCodes = read(openShelf);
        var readShelf = Callback(openCodes, openShelf, "<Open>b__1");
        var returnOne = Callback(read(returnCarried), returnCarried, "<ReturnCarried>b__0");
        if (SingleCall(originCodes, acceptAll) < 0 || SingleCall(originCodes, place) < 0 ||
            SingleCall(read(place), acceptOnce) < 0 || SingleCall(openCodes, remember) < 0 || readShelf == null ||
            SingleCall(read(readShelf), inMain) < 0 || returnOne == null || SingleCall(read(returnOne), origin) < 0) return null;

        failure = "nightrun_fallback_calls";
        var sweepOne = Callback(read(sweep), sweep, "<SweepToStore>b__0");
        if (sweepOne == null || !HasRestoreFallback(read(restore), origin, sendToStore) ||
            !HasGuardedFallback(read(sweepOne), origin, sendToStore, noteName, (int)lost, typeof(HashSet<GameItem>)) ||
            !HasGuardedFallback(read(returnStrays), origin, sendToStore, noteName, (int)lost, typeof(List<GameItem>))) return null;

        failure = "nightrun_ground_loss_calls";
        if (SingleCall(read(onlyGridsUp), inContainerGrid) < 0 ||
            !CallsExactly(read(restoreGround), inContainerGrid, 2)) return null;

        failure = string.Empty;
        return new NightRunTargets(inMain, remember, forget, endTrip, clear, origin, place, restore, sweepOne,
            returnStrays, inContainerGrid, sendToStore, noteName, lost);
    }

    private static MethodInfo? FindNoteName(IEnumerable<MethodInfo> methods, Type kind) =>
        Find(methods, "NoteName", typeof(void), typeof(string), kind, typeof(string));

    private static bool HasRestoreFallback(IReadOnlyList<CodeInstruction> codes, MethodInfo origin, MethodInfo sendToStore)
    {
        var call = SingleCall(codes, origin);
        var fallback = SingleCall(codes, sendToStore);
        return call >= 0 && fallback > call + 3 && codes[call + 2].opcode == OpCodes.Ldstr &&
            codes[call + 3].opcode == OpCodes.Ret && IsFalseBranch(codes[call + 1]) &&
            BranchTarget(codes, call + 1) == call + 4 &&
            AllPathsReach(codes, call + 4, fallback, index =>
                codes[index].opcode != OpCodes.Call && codes[index].opcode != OpCodes.Callvirt);
    }

    private static bool HasGuardedFallback(IReadOnlyList<CodeInstruction> codes, MethodInfo origin,
        MethodInfo sendToStore, MethodInfo noteName, int lost, Type collection)
    {
        var call = SingleCall(codes, origin);
        var fallback = SingleCall(codes, sendToStore);
        var note = SingleCall(codes, noteName);
        var remove = SingleCall(codes, collection, nameof(List<GameItem>.Remove), method =>
            !method.IsStatic && !method.IsGenericMethod && method.ReturnType == typeof(bool) &&
            method.GetParameters() is { Length: 1 } parameters && parameters[0].ParameterType == typeof(GameItem));
        if (call < 0 || fallback <= call + 1 || note <= fallback + 1 || remove <= note ||
            remove + 2 >= codes.Count || codes[remove + 1].opcode != OpCodes.Pop) return false;

        var branch = codes[call + 1];
        var target = BranchTarget(codes, call + 1);
        var resultStore = fallback + 1;
        if (branch.opcode == OpCodes.Brtrue || branch.opcode == OpCodes.Brtrue_S)
        {
            // In the sweep, the fallback jumps over the origin result before both paths store the outcome.
            if (target != fallback + 2 || !IsJump(codes[fallback + 1]) ||
                BranchTarget(codes, fallback + 1) != fallback + 3) return false;
            resultStore = fallback + 3;
        }
        else if (!IsFalseBranch(branch) || target <= call + 1 || target > fallback ||
                 !IsJump(codes[target - 1]) || BranchTarget(codes, target - 1) != fallback + 2) return false;

        if (resultStore >= note || !codes[resultStore].IsStloc()) return false;
        var resultLocal = codes[resultStore].LocalIndex();
        // Lost must jump over the success bookkeeping, including removal from the pending return collection.
        for (var i = note + 3; i < remove; i++)
        {
            if ((codes[i].opcode == OpCodes.Beq || codes[i].opcode == OpCodes.Beq_S) &&
                codes[i - 2].IsLdloc() && codes[i - 2].LocalIndex() == resultLocal &&
                codes[i - 1].LoadsConstant(lost) && BranchTarget(codes, i) == remove + 2 &&
                AllPathsReach(codes, resultStore + 1, i - 2, index =>
                    PreservesResult(codes, index, resultLocal, sendToStore.ReturnType))) return true;
        }
        return false;
    }

    private static bool PreservesResult(IReadOnlyList<CodeInstruction> codes, int index, int resultLocal, Type kind)
    {
        var code = codes[index];
        if (code.IsStloc()) return code.LocalIndex() != resultLocal;
        if ((code.opcode != OpCodes.Ldloca && code.opcode != OpCodes.Ldloca_S) || code.LocalIndex() != resultLocal)
            return true;

        // Both releases take the result's address only to format the enum in the return log.
        return index + 2 < codes.Count && codes[index + 1].opcode == OpCodes.Constrained &&
            Equals(codes[index + 1].operand, kind) && codes[index + 2].opcode == OpCodes.Callvirt &&
            codes[index + 2].operand is MethodInfo formatter && formatter.DeclaringType == typeof(object) &&
            formatter.Name == nameof(ToString) && !formatter.IsStatic && !formatter.IsGenericMethod &&
            formatter.ReturnType == typeof(string) && formatter.GetParameters().Length == 0;
    }

    private static bool AllPathsReach(IReadOnlyList<CodeInstruction> codes, int start, int end, Func<int, bool> permits)
    {
        if (start > end) return false;
        var reaches = new bool[end - start + 1];
        reaches[end - start] = true;
        // The audited blocks use only forward branches. Reject loops and exits from the checked range.
        for (var index = end - 1; index >= start; index--)
        {
            if (!permits(index)) continue;
            var flow = codes[index].opcode.FlowControl;
            if (flow is FlowControl.Branch or FlowControl.Cond_Branch)
            {
                var target = BranchTarget(codes, index);
                reaches[index - start] = target > index && target <= end && reaches[target - start] &&
                    (flow == FlowControl.Branch || reaches[index + 1 - start]);
            }
            else if (flow is FlowControl.Next or FlowControl.Call or FlowControl.Meta)
            {
                reaches[index - start] = reaches[index + 1 - start];
            }
        }
        return reaches[0];
    }

    private static bool IsFalseBranch(CodeInstruction code) => code.opcode == OpCodes.Brfalse || code.opcode == OpCodes.Brfalse_S;

    private static bool IsJump(CodeInstruction code) => code.opcode == OpCodes.Br || code.opcode == OpCodes.Br_S;

    private static int BranchTarget(IReadOnlyList<CodeInstruction> codes, int branch)
    {
        if (codes[branch].operand is not Label label) return -1;
        for (var index = 0; index < codes.Count; index++)
            if (codes[index].labels.Contains(label)) return index;
        return -1;
    }

    private static MethodInfo? FindSendToStore(IEnumerable<MethodInfo> methods)
    {
        var matching = methods.Where(method => method.Name == "SendToStore" && method.IsStatic && !method.IsGenericMethod &&
            method.ReturnType.DeclaringType == method.DeclaringType && method.ReturnType.Name == "Kind" && method.ReturnType.IsEnum &&
            Enum.GetUnderlyingType(method.ReturnType) == typeof(int) &&
            method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[]
            {
                typeof(GameItem), typeof(Func<GameItem, bool>), typeof(bool), typeof(string).MakeByRefType()
            }) && method.GetParameters()[3].IsOut).ToArray();
        return matching.Length == 1 ? matching[0] : null;
    }

    internal static object? FindLost(Type kind)
    {
        if (!kind.IsEnum || Enum.GetUnderlyingType(kind) != typeof(int) || !Enum.IsDefined(kind, "Lost")) return null;
        var lost = Enum.Parse(kind, "Lost");
        return Enum.GetValues(kind).Cast<object>().Count(candidate => Equals(candidate, lost)) == 1 ? lost : null;
    }

    private static MethodInfo? Callback(IEnumerable<CodeInstruction> codes, MethodInfo caller, string name)
    {
        var methods = codes.Where(code => code.opcode == OpCodes.Ldftn).Select(code => code.operand).OfType<MethodInfo>()
            .Where(method => method.DeclaringType?.DeclaringType == caller.DeclaringType && method.Name == name &&
                !method.IsStatic && !method.IsGenericMethod && method.ReturnType == typeof(void) && method.GetParameters().Length == 0)
            .ToArray();
        return methods.Length == 1 ? methods[0] : null;
    }

    internal static int SingleCall(IReadOnlyList<CodeInstruction> codes, MethodInfo target) =>
        SingleCall(codes, target.DeclaringType!, target.Name, method => Equals(method, target));

    private static int SingleCall(IReadOnlyList<CodeInstruction> codes, Type owner, string name, Func<MethodInfo, bool> matches)
    {
        var index = -1;
        for (var current = 0; current < codes.Count; current++)
        {
            var code = codes[current];
            if (!NamesCall(code, owner, name) || code.operand is not MethodInfo method) continue;
            if (index >= 0 || !matches(method)) return -1;
            index = current;
        }
        return index;
    }

    private static bool CallsExactly(IEnumerable<CodeInstruction> codes, MethodInfo target, int count)
    {
        var matching = codes.Where(code => NamesCall(code, target.DeclaringType!, target.Name)).ToArray();
        return matching.Length == count && matching.All(code => Equals(code.operand, target));
    }

    private static bool NamesCall(CodeInstruction code, Type owner, string name) =>
        (code.opcode == OpCodes.Call || code.opcode == OpCodes.Callvirt) && code.operand is MethodInfo method &&
        method.DeclaringType == owner && method.Name == name;

    private static MethodInfo? Find(IEnumerable<MethodInfo> methods, string name, Type returns, params Type[] parameters)
    {
        var matching = methods.Where(method => method.Name == name && method.IsStatic && !method.IsGenericMethod &&
            method.ReturnType == returns && method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters) &&
            method.GetParameters().All(parameter => parameter.ParameterType.IsByRef == parameter.IsOut)).ToArray();
        return matching.Length == 1 ? matching[0] : null;
    }
}
