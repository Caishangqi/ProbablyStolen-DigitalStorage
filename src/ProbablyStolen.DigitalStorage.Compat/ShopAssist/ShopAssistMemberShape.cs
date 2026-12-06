using System;
using System.Linq;
using System.Reflection;

namespace ProbablyStolen.DigitalStorage.Compat.ShopAssist;

internal static class ShopAssistMemberShape
{
    internal static bool Method(MethodInfo? method, Type owner, bool isStatic, Type returns, params Type[] parameters) =>
        method != null && method.DeclaringType == owner && method.IsStatic == isStatic && !method.IsGenericMethod &&
        method.ReturnType == returns && Parameters(method, parameters);

    internal static bool Parameters(MethodBase method, params Type[] parameters) =>
        method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters);

    internal static bool Field(FieldInfo? field, Type owner, bool isStatic, Type type, bool writable = false) =>
        field != null && field.DeclaringType == owner && field.IsStatic == isStatic && field.FieldType == type &&
        (!writable || !field.IsInitOnly && !field.IsLiteral);

    internal static MethodInfo? Unique(MethodInfo[] methods, string name, Type owner, bool isStatic, Type returns,
        params Type[] parameters)
    {
        MethodInfo? match = null;
        foreach (var method in methods)
        {
            if (method.Name != name || !Method(method, owner, isStatic, returns, parameters)) continue;
            if (match != null) return null;
            match = method;
        }

        return match;
    }
}
