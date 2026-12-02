using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

internal sealed class NightRunTargets
{
    internal const int LostReturnCode = 4;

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

    private NightRunTargets(MethodInfo inMain, MethodInfo remember, MethodInfo forget, MethodInfo endTrip, MethodInfo clear,
        MethodInfo tryOrigin, MethodInfo tryPlaceAt, MethodInfo restore, MethodInfo sweep, MethodInfo returnStrays,
        MethodInfo inContainerGrid, MethodInfo sendToStore, MethodInfo noteName)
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
    }

    internal static NightRunTargets? Resolve(Func<MethodBase, IReadOnlyList<(OpCode Opcode, object? Operand)>> read, out string failure)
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
        if (sweepOne == null || !HasFallback(read(restore), origin, sendToStore, branchOnSuccess: false) ||
            !HasFallback(read(sweepOne), origin, sendToStore, branchOnSuccess: true, noteName) ||
            !HasFallback(read(returnStrays), origin, sendToStore, branchOnSuccess: false, noteName)) return null;

        failure = "nightrun_ground_loss_calls";
        if (SingleCall(read(onlyGridsUp), inContainerGrid) < 0 ||
            !CallsExactly(read(restoreGround), inContainerGrid, 2)) return null;

        failure = string.Empty;
        return new NightRunTargets(inMain, remember, forget, endTrip, clear, origin, place, restore, sweepOne,
            returnStrays, inContainerGrid, sendToStore, noteName);
    }

    private static MethodInfo? FindNoteName(IEnumerable<MethodInfo> methods, Type kind) =>
        Find(methods, "NoteName", typeof(void), typeof(string), kind, typeof(string));

    private static bool HasFallback(IReadOnlyList<(OpCode Opcode, object? Operand)> codes, MethodInfo origin,
        MethodInfo sendToStore, bool branchOnSuccess, MethodInfo? noteName = null)
    {
        var call = SingleCall(codes, origin);
        var fallback = SingleCall(codes, sendToStore);
        if (call < 0 || call + 1 >= codes.Count || fallback <= call + 1 ||
            (noteName != null && SingleCall(codes, noteName) <= fallback)) return false;
        var branch = codes[call + 1].Opcode;
        return branchOnSuccess ? branch == OpCodes.Brtrue || branch == OpCodes.Brtrue_S :
            branch == OpCodes.Brfalse || branch == OpCodes.Brfalse_S;
    }

    private static MethodInfo? FindSendToStore(IEnumerable<MethodInfo> methods)
    {
        var matching = methods.Where(method => method.Name == "SendToStore" && method.IsStatic && !method.IsGenericMethod &&
            method.ReturnType.DeclaringType == method.DeclaringType && method.ReturnType.Name == "Kind" && method.ReturnType.IsEnum &&
            Enum.GetUnderlyingType(method.ReturnType) == typeof(int) && Enum.GetName(method.ReturnType, LostReturnCode) == "Lost" &&
            method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[]
            {
                typeof(GameItem), typeof(Func<GameItem, bool>), typeof(bool), typeof(string).MakeByRefType()
            }) && method.GetParameters()[3].IsOut).ToArray();
        return matching.Length == 1 ? matching[0] : null;
    }

    private static MethodInfo? Callback(IEnumerable<(OpCode Opcode, object? Operand)> codes, MethodInfo caller, string name)
    {
        var methods = codes.Where(code => code.Opcode == OpCodes.Ldftn).Select(code => code.Operand).OfType<MethodInfo>()
            .Where(method => method.DeclaringType?.DeclaringType == caller.DeclaringType && method.Name == name &&
                !method.IsStatic && !method.IsGenericMethod && method.ReturnType == typeof(void) && method.GetParameters().Length == 0)
            .ToArray();
        return methods.Length == 1 ? methods[0] : null;
    }

    internal static int SingleCall(IReadOnlyList<(OpCode Opcode, object? Operand)> codes, MethodInfo target)
    {
        var index = -1;
        for (var current = 0; current < codes.Count; current++)
        {
            var code = codes[current];
            if (!NamesCall(code, target)) continue;
            if (index >= 0 || !Equals(code.Operand, target)) return -1;
            index = current;
        }
        return index;
    }

    private static bool CallsExactly(IEnumerable<(OpCode Opcode, object? Operand)> codes, MethodInfo target, int count)
    {
        var matching = codes.Where(code => NamesCall(code, target)).ToArray();
        return matching.Length == count && matching.All(code => Equals(code.Operand, target));
    }

    private static bool NamesCall((OpCode Opcode, object? Operand) code, MethodInfo target) =>
        (code.Opcode == OpCodes.Call || code.Opcode == OpCodes.Callvirt) && code.Operand is MethodInfo method &&
        method.DeclaringType == target.DeclaringType && method.Name == target.Name;

    private static MethodInfo? Find(IEnumerable<MethodInfo> methods, string name, Type returns, params Type[] parameters)
    {
        var matching = methods.Where(method => method.Name == name && method.IsStatic && !method.IsGenericMethod &&
            method.ReturnType == returns && method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters) &&
            method.GetParameters().All(parameter => parameter.ParameterType.IsByRef == parameter.IsOut)).ToArray();
        return matching.Length == 1 ? matching[0] : null;
    }
}
