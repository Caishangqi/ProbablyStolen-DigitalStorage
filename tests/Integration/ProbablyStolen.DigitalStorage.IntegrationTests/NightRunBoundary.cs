using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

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

    internal static IEnumerable<KeyValuePair<OpCode, object>> Read(MethodBase method)
    {
        var origin = Require(typeof(HomeReturn), nameof(HomeReturn.TryOrigin));
        var fallback = Require(typeof(HomeReturn), nameof(HomeReturn.SendToStore));
        var note = Require(typeof(HomeReturn), nameof(HomeReturn.NoteName));
        var container = Require(typeof(RunSession), nameof(RunSession.InContainerGrid));
        return method.Name switch
        {
            nameof(HomeReturn.TryOrigin) => new[] { Call(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll)), Call(typeof(HomeReturn), nameof(HomeReturn.TryPlaceAt)) },
            nameof(HomeReturn.TryPlaceAt) => new[] { Call(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce)) },
            nameof(StoreShelf.Open) => new[] { Callback(typeof(StoreShelf), "<Open>b__1"), Call(typeof(HomeReturn), nameof(HomeReturn.Remember)) },
            "<Open>b__1" => new[] { Call(typeof(StoreShelf), nameof(StoreShelf.InMain)) },
            nameof(HomeReturn.ReturnCarried) => new[] { Callback(typeof(HomeReturn), "<ReturnCarried>b__0") },
            "<ReturnCarried>b__0" => new[] { Call(origin) },
            nameof(StoreShelf.SweepToStore) => new[] { Callback(typeof(StoreShelf), "<SweepToStore>b__0") },
            "<SweepToStore>b__0" => new[] { Call(origin), new(OpCodes.Brtrue_S, new object()), Call(fallback), Call(note) },
            nameof(StoreShelf.Restore) => new[] { Call(origin), new(OpCodes.Brfalse_S, new object()), Call(fallback) },
            nameof(GameBridge.ReturnStrays) => new[] { Call(origin), new(OpCodes.Brfalse_S, new object()), Call(fallback), Call(note) },
            nameof(RunSession.OnlyGridsUp) => new[] { Call(container) },
            nameof(RunSession.RestoreGround) => new[] { Call(container), Call(container) },
            _ => Array.Empty<KeyValuePair<OpCode, object>>()
        };
    }

    private static KeyValuePair<OpCode, object> Callback(Type type, string name) => new(OpCodes.Ldftn,
        type.GetNestedTypes(BindingFlags.NonPublic).SelectMany(nested => nested.GetMethods(Methods)).Single(method => method.Name == name));

    private static KeyValuePair<OpCode, object> Call(MethodInfo method) => new(OpCodes.Call, method);
    private static KeyValuePair<OpCode, object> Call(Type type, string name) => Call(Require(type, name));
    private static MethodInfo Require(Type type, string name) => type.GetMethod(name, Methods)!;
}
