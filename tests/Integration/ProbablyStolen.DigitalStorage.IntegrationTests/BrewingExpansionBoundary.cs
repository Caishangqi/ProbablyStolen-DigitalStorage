using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace BrewingExpansion.Formal;

internal static class BrewingManualDelivery
{
    internal static void Deliver() => throw new NotSupportedException();

    internal sealed class Check
    {
        internal bool Matches(GameItem item) => item.identifier == "be_brewing_manual";
    }
}

internal static class CertificateCounterSave
{
    private static void RestoreCounter(bool manualsOnly) => throw new NotSupportedException();
    private static void RestoreCounter(int incompatible) => throw new NotSupportedException();

    internal sealed class Check
    {
        internal bool Matches(GameItem item) => item.identifier == "be_brewing_manual";
    }
}

internal static class ManualCheckInstructions
{
    internal static List<CodeInstruction> For(MethodBase method)
    {
        var predicate = method.DeclaringType == typeof(BrewingManualDelivery)
            ? AccessTools.Method(typeof(BrewingManualDelivery.Check), nameof(BrewingManualDelivery.Check.Matches))
            : AccessTools.Method(typeof(CertificateCounterSave.Check), nameof(CertificateCounterSave.Check.Matches));
        return Create(predicate);
    }

    internal static List<CodeInstruction> Create(MethodInfo predicate) => new()
    {
        new(OpCodes.Ldc_I4_1),
        new(OpCodes.Callvirt, AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.FindAllItem), new[] { typeof(bool) })),
        new(OpCodes.Ldloc_0),
        new(OpCodes.Ldftn, predicate),
        new(OpCodes.Newobj, typeof(Func<GameItem, bool>).GetConstructors().Single()),
        new(OpCodes.Call, ((Func<IEnumerable<GameItem>, Func<GameItem, bool>, bool>)Enumerable.Any).Method)
    };
}
