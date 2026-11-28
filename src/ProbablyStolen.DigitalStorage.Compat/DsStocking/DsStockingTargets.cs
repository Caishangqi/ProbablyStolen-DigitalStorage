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

    internal static MethodInfo? RunAndNotify(IReadOnlyList<MethodInfo> methods) => FindUnique(methods, "RunAndNotify", method =>
        method.ReturnType == typeof(void) && method.GetParameters().Length == 0);

    internal static MethodInfo? Run(IReadOnlyList<MethodInfo> methods) => FindUnique(methods, "Run", method =>
        IsNestedType(method, method.ReturnType, "Report") && method.GetParameters().Length == 0);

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
        return target != null || !methods.Any(method => method.Name == name);
    }

    internal static ConstructorInfo? FoundConstructor() => AccessTools.Constructor(AccessTools.TypeByName("DsStocking.Found"));

    internal static FieldInfo? FoundItem() => AccessTools.Field("DsStocking.Found:Item");

    internal static FieldInfo? FoundHolder() => AccessTools.Field("DsStocking.Found:Holder");

    internal static FieldInfo? FoundWhere() => AccessTools.Field("DsStocking.Found:Where");

    internal static MethodInfo? ContainerKept() => FindUnique(
        AccessTools.GetDeclaredMethods(AccessTools.TypeByName("DsStocking.KeepRules")), "ContainerKept",
        method => TakesItem(method, typeof(bool)));

    // The scanner can find a retained overload even when the upstream run now calls a different one.
    internal static bool CallsExpectedOverload(IEnumerable<KeyValuePair<OpCode, object>> instructions, MethodInfo target)
    {
        var found = false;
        foreach (var (opcode, operand) in instructions)
        {
            if ((opcode != OpCodes.Call && opcode != OpCodes.Callvirt) || operand is not MethodInfo method ||
                method.Name != target.Name || method.DeclaringType != target.DeclaringType) continue;
            if (!method.Equals(target)) return false;
            found = true;
        }

        return found;
    }

    private static MethodInfo? FindUnique(IReadOnlyList<MethodInfo> methods, string name, Func<MethodInfo, bool> matches)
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

    private static bool TakesItem(MethodInfo method, Type returns)
    {
        var parameters = method.GetParameters();
        return method.ReturnType == returns && parameters.Length == 1 && parameters[0].ParameterType == typeof(GameItem);
    }
}
