using System;
using System.Linq;
using System.Reflection;

namespace ProbablyStolen.DigitalStorage.Compat;

internal static class MemberBinding
{
    internal static bool Matches(MethodInfo? method, bool isStatic, Type result, params Type[] parameters) =>
        method != null && method.IsStatic == isStatic && !method.ContainsGenericParameters && method.ReturnType == result &&
        method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters);

    // The signature is not read from T, because the game's mod scanner refuses member lookups on a type it cannot name.
    internal static T? Bind<T>(MethodInfo? method, Type result, params Type[] parameters) where T : Delegate =>
        Matches(method, true, result, parameters) ? (T)method!.CreateDelegate(typeof(T)) : null;
}
