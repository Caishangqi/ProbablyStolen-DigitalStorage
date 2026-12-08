using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace NightRun;

internal static class HomeReturn
{
    public enum Kind { Origin, Store, Stay, Counter, Lost }
    internal static void Remember(GameItem root) => throw new InvalidOperationException();
    internal static void Forget(GameItem root) => throw new InvalidOperationException();
    internal static void EndTrip() => throw new InvalidOperationException();
    internal static void Clear() => throw new InvalidOperationException();
    internal static bool TryOrigin(GameItem root, out string where) => throw new InvalidOperationException();
    internal static bool TryPlaceAt(GameItem root, GameInventory where, GridShape shape, int units, string tag) => throw new InvalidOperationException();
    internal static Kind SendToStore(GameItem root, Func<GameItem, bool> stillOut, bool allowBag, out string where) => throw new InvalidOperationException();
    internal static void NoteName(string name, Kind kind, string where) => throw new InvalidOperationException();
    internal static int ReturnCarried()
    {
        var count = 0;
        Action callback = () => count++;
        GC.KeepAlive(callback);
        return count;
    }
}

internal static class StoreShelf
{
    internal static List<GameItem> InMain(EmporiumEntry store) => throw new InvalidOperationException();
    internal static string Restore(GameItem root) => throw new InvalidOperationException();
    internal static int SweepToStore(bool keep)
    {
        Action callback = () => keep = false;
        GC.KeepAlive(callback);
        return keep ? 1 : 0;
    }

    internal static bool Open(Action onClosed)
    {
        Action first = static () => { };
        Action collect = () => GC.KeepAlive(onClosed);
        GC.KeepAlive(first);
        GC.KeepAlive(collect);
        return false;
    }
}

internal static class GameBridge
{
    internal static void ReturnStrays(List<GameItem> roots) => throw new InvalidOperationException();
}

internal static class RunSession
{
    internal static bool InContainerGrid(GameItem root) => throw new InvalidOperationException();
    internal static string RestoreGround(int room) => throw new InvalidOperationException();
    internal static bool OnlyGridsUp(GameItem root, GameItem top) => throw new InvalidOperationException();
}

internal static class CallSites
{
    private const BindingFlags Methods = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    internal static List<CodeInstruction> Read(MethodBase method)
    {
        var origin = Require(typeof(HomeReturn), nameof(HomeReturn.TryOrigin));
        var fallback = Require(typeof(HomeReturn), nameof(HomeReturn.SendToStore));
        var note = Require(typeof(HomeReturn), nameof(HomeReturn.NoteName));
        var container = Require(typeof(RunSession), nameof(RunSession.InContainerGrid));
        return (method.Name switch
        {
            nameof(HomeReturn.TryOrigin) => new[] { Call(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll)), Call(typeof(HomeReturn), nameof(HomeReturn.TryPlaceAt)) },
            nameof(HomeReturn.TryPlaceAt) => new[] { Call(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce)) },
            nameof(StoreShelf.Open) => new[] { Callback(typeof(StoreShelf), "<Open>b__1"), Call(typeof(HomeReturn), nameof(HomeReturn.Remember)) },
            "<Open>b__1" => new[] { Call(typeof(StoreShelf), nameof(StoreShelf.InMain)) },
            nameof(HomeReturn.ReturnCarried) => new[] { Callback(typeof(HomeReturn), "<ReturnCarried>b__0") },
            "<ReturnCarried>b__0" => new[] { Call(origin) },
            nameof(StoreShelf.SweepToStore) => new[] { Callback(typeof(StoreShelf), "<SweepToStore>b__0") },
            "<SweepToStore>b__0" => ReturnFlow(origin, fallback, note, typeof(HashSet<GameItem>)),
            nameof(StoreShelf.Restore) => RestoreFlow(origin, fallback),
            nameof(GameBridge.ReturnStrays) => ReturnFlow(origin, fallback, note, typeof(List<GameItem>)),
            nameof(RunSession.OnlyGridsUp) => new[] { Call(container) },
            nameof(RunSession.RestoreGround) => new[] { Call(container), Call(container) },
            _ => Array.Empty<CodeInstruction>()
        }).ToList();
    }

    private static CodeInstruction[] RestoreFlow(MethodInfo origin, MethodInfo fallback)
    {
        var labels = new DynamicMethod("RestoreFlow", typeof(void), Type.EmptyTypes).GetILGenerator();
        var retry = labels.DefineLabel();
        var exit = labels.DefineLabel();
        return new[] { Call(origin), new(OpCodes.Brfalse_S, retry), new(OpCodes.Ldstr, "origin"), new(OpCodes.Ret),
            At(Call(fallback), retry), At(new CodeInstruction(OpCodes.Ret), exit) };
    }

    private static CodeInstruction[] ReturnFlow(MethodInfo origin, MethodInfo fallback, MethodInfo note, Type collection)
    {
        var labels = new DynamicMethod("ReturnFlow", typeof(void), Type.EmptyTypes).GetILGenerator();
        var alternate = labels.DefineLabel();
        var join = labels.DefineLabel();
        var skipped = labels.DefineLabel();
        var code = new List<CodeInstruction> { Call(origin) };
        if (collection == typeof(HashSet<GameItem>))
        {
            code.AddRange(new CodeInstruction[] { new(OpCodes.Brtrue_S, alternate), Call(fallback), new(OpCodes.Br_S, join),
                At(new CodeInstruction(OpCodes.Ldc_I4_0), alternate), At(new CodeInstruction(OpCodes.Stloc_0), join) });
        }
        else
        {
            code.AddRange(new CodeInstruction[] { new(OpCodes.Brfalse_S, alternate), new(OpCodes.Ldc_I4_0), new(OpCodes.Stloc_0),
                new(OpCodes.Br_S, join), At(Call(fallback), alternate), new(OpCodes.Stloc_0) });
        }
        var noteCall = Call(note);
        if (collection == typeof(List<GameItem>)) noteCall.labels.Add(join);
        code.AddRange(new CodeInstruction[] { noteCall, new(OpCodes.Ldloc_0), new(OpCodes.Ldc_I4_4),
            new(OpCodes.Beq_S, skipped), Call(Require(collection, "Remove")), new(OpCodes.Pop), At(new CodeInstruction(OpCodes.Ret), skipped) });
        return code.ToArray();
    }

    private static CodeInstruction At(CodeInstruction instruction, Label label)
    {
        instruction.labels.Add(label);
        return instruction;
    }

    private static CodeInstruction Callback(Type type, string name) => new(OpCodes.Ldftn,
        type.GetNestedTypes(BindingFlags.NonPublic).SelectMany(nested => nested.GetMethods(Methods)).Single(method => method.Name == name));

    private static CodeInstruction Call(MethodInfo method) => new(OpCodes.Call, method);
    private static CodeInstruction Call(Type type, string name) => Call(Require(type, name));
    private static MethodInfo Require(Type type, string name) => type.GetMethod(name, Methods)!;
}
