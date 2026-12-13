using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.DsStocking;

internal static class DsStockingTargets
{
    internal const string ModId = "ds_stocking";

    internal static readonly string[] VerifiedVersions = { "0.4.10" };

    // The mod scanner traces each type lookup to the literal in this method.
    internal static List<MethodInfo> StockerMethods() => AccessTools.GetDeclaredMethods(AccessTools.TypeByName("DsStocking.Stocker"));

    internal static List<MethodInfo> SourcesMethods() => AccessTools.GetDeclaredMethods(AccessTools.TypeByName("DsStocking.Sources"));

    internal static List<MethodInfo> KeepRulesMethods() => AccessTools.GetDeclaredMethods(AccessTools.TypeByName("DsStocking.KeepRules"));

    internal static MethodInfo? RunAndNotify(IReadOnlyList<MethodInfo> methods) => FindUnique(methods, "RunAndNotify", method =>
        method.ReturnType == typeof(void) && method.GetParameters().Length == 0);

    internal static MethodInfo? Run(IReadOnlyList<MethodInfo> methods) => FindUnique(methods, "Run", method =>
        IsNestedType(method, method.ReturnType, "Report") && method.GetParameters().Length == 0);

    internal static bool TryRunBarter(IReadOnlyList<MethodInfo> methods, out MethodInfo? target)
    {
        const string name = "RunBarter";
        target = FindUnique(methods, name, method => IsNestedType(method, method.ReturnType, "Report") &&
            ParametersMatch(method, typeof(StoreClient), typeof(EmporiumEntry), typeof(GameGridInventory)));
        return target != null || !HasMethod(methods, name);
    }

    internal static MethodInfo? Collect(IReadOnlyList<MethodInfo> methods, Type foundType) => FindUnique(methods, "Collect", method =>
        method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(List<>) &&
        method.ReturnType.GetGenericArguments()[0] == foundType && method.GetParameters().Length == 0);

    internal static MethodInfo? PutUp(IReadOnlyList<MethodInfo> methods) => FindUnique(methods, "PutUp", method =>
    {
        var parameters = method.GetParameters();
        return IsNestedType(method, method.ReturnType, "Put") && parameters.Length is 8 or 9 &&
            IsNestedType(method, parameters[0].ParameterType, "Candidate") &&
            parameters[1].ParameterType == typeof(int) && parameters[2].ParameterType == typeof(GameGridInventory) &&
            parameters[3].ParameterType == typeof(StoreClient) && parameters[4].ParameterType == typeof(long) &&
            IsOut(parameters[5], typeof(string)) && IsOut(parameters[6], typeof(long)) && IsOut(parameters[7], typeof(bool)) &&
            (parameters.Length == 8 || IsOut(parameters[8], typeof(bool)));
    });

    internal static MethodInfo? SendBack(IReadOnlyList<MethodInfo> methods) => FindUnique(methods, "SendBack", method =>
    {
        var parameters = method.GetParameters();
        return method.ReturnType == typeof(bool) && parameters.Length == 5 &&
            parameters[0].ParameterType == typeof(GameItem) && parameters[1].ParameterType == typeof(bool) &&
            IsNestedType(method, parameters[2].ParameterType, "Origin") &&
            parameters[3].ParameterType == typeof(GameGridInventory) && parameters[4].ParameterType == typeof(Dictionary<GameItem, int>);
    });

    internal static MethodInfo? PutBack(IReadOnlyList<MethodInfo> methods) => FindUnique(methods, "PutBack", method =>
    {
        var parameters = method.GetParameters();
        return method.ReturnType == typeof(bool) && parameters.Length == 3 &&
            parameters[0].ParameterType == typeof(GameItem) && IsNestedType(method, parameters[1].ParameterType, "Origin") &&
            parameters[2].ParameterType == typeof(GameInventory);
    });

    internal static bool TryMachineWorkingReason(IReadOnlyList<MethodInfo> methods, out MethodInfo? target)
    {
        const string name = "MachineWorkingReason";
        target = FindUnique(methods, name, method => TakesItem(method, typeof(string)));
        return target != null || !HasMethod(methods, name);
    }

    internal static MethodInfo? MerchantWaterCandidates(IReadOnlyList<MethodInfo> methods, Type candidateType) =>
        FindUnique(methods, "AppendMerchantWaterCandidates", method =>
        {
            var parameters = method.GetParameters();
            return method.ReturnType == typeof(void) && parameters.Length == 7 &&
                parameters[0].ParameterType == typeof(StoreClient) &&
                parameters[1].ParameterType == typeof(HashSet<GameItem>) &&
                parameters[2].ParameterType.IsGenericType &&
                parameters[2].ParameterType.GetGenericTypeDefinition() == typeof(List<>) &&
                parameters[2].ParameterType.GetGenericArguments()[0] == candidateType &&
                parameters[3].ParameterType == typeof(bool) && parameters[4].ParameterType == typeof(bool) &&
                parameters[5].ParameterType == typeof(bool) && parameters[6].ParameterType == typeof(int);
        });

    internal static ConstructorInfo? FoundConstructor() => AccessTools.Constructor(AccessTools.TypeByName("DsStocking.Found"));

    internal static FieldInfo? FoundItem() => AccessTools.Field("DsStocking.Found:Item");

    internal static FieldInfo? FoundHolder() => AccessTools.Field("DsStocking.Found:Holder");

    internal static FieldInfo? FoundWhere() => AccessTools.Field("DsStocking.Found:Where");

    internal static FieldInfo? MaxSellUnits() => AccessTools.Field("DsStocking.Stocker+Candidate:MaxSellUnits");

    internal static FieldInfo? CandidateFound() => AccessTools.Field("DsStocking.Stocker+Candidate:F");

    internal static FieldInfo? CandidateUnits() => AccessTools.Field("DsStocking.Stocker+Candidate:Units");

    internal static MethodInfo? ApplyReserves(IReadOnlyList<MethodInfo> methods, Type candidateType) =>
        FindUnique(methods, "ApplyReserves", method =>
        {
            var parameters = method.GetParameters();
            if (method.ReturnType != typeof(void) || parameters.Length != 6 ||
                parameters[0].ParameterType != typeof(List<>).MakeGenericType(candidateType) ||
                parameters[2].ParameterType != typeof(bool) || parameters[3].ParameterType != typeof(int) ||
                parameters[4].ParameterType != typeof(bool) || parameters[5].ParameterType != typeof(bool)) return false;
            var lefts = parameters[1].ParameterType;
            if (!lefts.IsGenericType || lefts.GetGenericTypeDefinition() != typeof(Dictionary<,>)) return false;
            var args = lefts.GetGenericArguments();
            return args[0] == typeof(string) && IsNestedType(method, args[1], "Left");
        });

    internal static FieldInfo? SlotInventory() => AccessTools.Field("DsStocking.Sources+PanelEntry:Inv");

    internal static FieldInfo? SlotKey() => AccessTools.Field("DsStocking.Sources+PanelEntry:SlotKey");

    internal static MethodInfo? ContainerKept(IReadOnlyList<MethodInfo> methods) =>
        Exact(methods, "ContainerKept", typeof(bool), typeof(GameItem));

    internal static MethodInfo? Exact(IReadOnlyList<MethodInfo> methods, string name, Type returns, params Type[] parameters) =>
        FindUnique(methods, name, method => method.ReturnType == returns && ParametersMatch(method, parameters));

    internal static bool HasMethod(IReadOnlyList<MethodInfo> methods, string name) => methods.Any(method => method.Name == name);

    internal static MethodInfo? CalledMethod(OpCode opcode, object? operand) =>
        opcode == OpCodes.Call || opcode == OpCodes.Callvirt ? operand as MethodInfo : null;

    internal static bool TryPurchaseScan(MethodInfo?[] calls, MethodInfo collect, MethodInfo putUp,
        out int scan, out MethodInfo? waterPreparation) =>
        TryPurchaseScan(calls, collect, putUp, null, Array.Empty<MethodInfo>(), out scan, out waterPreparation);

    internal static bool TryPurchaseScan(MethodInfo?[] calls, MethodInfo collect, MethodInfo putUp,
        MethodInfo? merchantWaterCandidates, IReadOnlyList<MethodInfo> merchantWaterCalls,
        out int scan, out MethodInfo? waterPreparation)
    {
        scan = Array.IndexOf(calls, collect);
        waterPreparation = null;
        var placement = Array.IndexOf(calls, putUp);
        if (scan < 0 || placement <= scan) return false;

        var refillScan = Array.IndexOf(calls, collect, scan + 1);
        var waterCall = Array.FindIndex(calls, scan + 1, IsWaterPreparationCall);
        if (refillScan >= 0)
        {
            if (waterCall <= placement || waterCall >= refillScan || Array.IndexOf(calls, collect, refillScan + 1) >= 0 ||
                Array.FindIndex(calls, waterCall + 1, IsWaterPreparationCall) >= 0 ||
                calls[waterCall] is not { } legacyWater || !IsWaterPreparation(legacyWater, collect.ReturnType)) return false;
            waterPreparation = legacyWater;
            return merchantWaterCandidates == null || !calls.Any(call => Equals(call, merchantWaterCandidates));
        }

        if (waterCall < 0) return merchantWaterCandidates == null || !calls.Any(call => Equals(call, merchantWaterCandidates));
        if (waterCall <= placement || merchantWaterCandidates == null || Array.FindIndex(calls, waterCall + 1,
                call => Equals(call, merchantWaterCandidates)) < 0 ||
            calls.Count(call => Equals(call, merchantWaterCandidates)) != 1 ||
            merchantWaterCalls.Count(call => Equals(call, collect)) != 1 ||
            calls.Skip(waterCall + 1).Any(call => Equals(call, collect)) ||
            calls[waterCall] is not { } merchantWater || !IsWaterPreparation(merchantWater, collect.ReturnType)) return false;

        waterPreparation = merchantWater;
        return true;
    }

    private static bool IsWaterPreparationCall(MethodInfo? method) =>
        method is { Name: "TryPrepare", DeclaringType.FullName: "DsStocking.WaterChain" };

    private static bool IsWaterPreparation(MethodInfo method, Type sources)
    {
        if (!method.IsStatic || method.IsGenericMethod || method.ReturnType != typeof(string)) return false;
        var parameters = method.GetParameters();
        if (parameters.Length != 5 || parameters[0].ParameterType != typeof(StoreClient) ||
            parameters[1].ParameterType != typeof(bool) || parameters[2].ParameterType != sources ||
            !IsOut(parameters[3], typeof(HashSet<GameItem>)) || !parameters[4].IsOut ||
            !parameters[4].ParameterType.IsByRef) return false;
        var stats = parameters[4].ParameterType.GetElementType();
        return stats is { IsValueType: true } && IsNestedType(method, stats, "BatchStats");
    }

    // The scanner can find a retained overload even when the upstream run now calls a different one.
    internal static bool CallsExpectedOverload(IEnumerable<KeyValuePair<OpCode, object>> instructions, MethodInfo target)
    {
        var found = false;
        foreach (var (opcode, operand) in instructions)
        {
            if (CalledMethod(opcode, operand) is not { } method || method.Name != target.Name ||
                method.DeclaringType != target.DeclaringType) continue;
            if (!method.Equals(target)) return false;
            found = true;
        }

        return found;
    }

    internal static MethodInfo? FindUnique(IReadOnlyList<MethodInfo> methods, string name, Func<MethodInfo, bool> matches)
    {
        MethodInfo? result = null;
        foreach (var method in methods)
        {
            if (method.Name != name || !method.IsStatic || method.IsGenericMethod || !matches(method)) continue;
            if (result != null) return null;
            result = method;
        }

        return result;
    }

    private static bool IsNestedType(MethodInfo method, Type type, string name) =>
        type.DeclaringType == method.DeclaringType && type.Name == name;

    private static bool IsOut(ParameterInfo parameter, Type type) =>
        parameter.IsOut && parameter.ParameterType == type.MakeByRefType();

    private static bool TakesItem(MethodInfo method, Type returns) =>
        method.ReturnType == returns && ParametersMatch(method, typeof(GameItem));

    private static bool ParametersMatch(MethodInfo method, params Type[] types) =>
        method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(types);
}
