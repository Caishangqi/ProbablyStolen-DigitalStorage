using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NightRun.Rules;

namespace NightRun.Rules
{
    public enum HomeKind { Origin, Store, Stay, Crate, Lost, Moved, Text }

    public enum HomeSpot { First, Shop, Bay, Crate, None }

    public sealed class HomeRoute { }
}

namespace NightRun
{
    internal static class HomeReturn
    {
        internal delegate bool FirstTry(out string where);

        private sealed class Hands
        {
            public bool Try(HomeSpot spot, GameItem root, out string where) => throw new InvalidOperationException();
            public void Note(string name, HomeKind kind, string where) => throw new InvalidOperationException();
        }

        public static void Remember(GameItem root) => throw new InvalidOperationException();
        public static void Forget(GameItem root) => throw new InvalidOperationException();
        public static void EndTrip() => throw new InvalidOperationException();
        public static void Clear() => throw new InvalidOperationException();
        public static bool TryOrigin(GameItem root, out string where) => throw new InvalidOperationException();
        private static bool TryOriginCore(GameItem root, out string where) => throw new InvalidOperationException();
        internal static bool TryPlaceAt(GameItem root, GameInventory where, GridShape shape, int units, string tag) => throw new InvalidOperationException();

        internal static HomeKind Send(HomeRoute route, GameItem root, Func<GameItem, bool> stillOut, out string where,
            FirstTry? first = null, Action<HomeKind, string>? said = null) => throw new InvalidOperationException();
    }

    internal static class StoreShelf
    {
        public static bool IsOpen { get; private set; }
        internal static List<GameItem> InMain(EmporiumEntry store) => throw new InvalidOperationException();
        internal static string Restore(GameItem root) => throw new InvalidOperationException();
    }

    internal static class GameBridge
    {
        internal static bool InContainerGrid(GameItem root) => throw new InvalidOperationException();
    }

    internal static class RunSession
    {
        internal static class RoomGround
        {
            private static string Restore(int room) => throw new InvalidOperationException();
            private static bool OnlyGridsUp(GameItem root, GameItem top) => throw new InvalidOperationException();
        }
    }

    internal static class CallSites
    {
        private const BindingFlags Methods = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        internal static List<CodeInstruction> Read(MethodBase method) => ((method.DeclaringType!.Name + "." + method.Name) switch
        {
            "HomeReturn.TryOrigin" => new[] { Call(typeof(HomeReturn), "TryOriginCore") },
            "HomeReturn.TryOriginCore" => new[] { Call(typeof(HomeReturn), "TryPlaceAt"), Call(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll)) },
            "StoreShelf.Restore" => new[] { Call(typeof(HomeReturn), "Send"), Call(typeof(ModHelper), nameof(ModHelper.MoveItemToAfterhours)) },
            "RoomGround.Restore" => new[] { Call(typeof(GameBridge), "InContainerGrid"), Call(typeof(GameBridge), "InContainerGrid") },
            "RoomGround.OnlyGridsUp" => new[] { Call(typeof(GameBridge), "InContainerGrid") },
            _ => Array.Empty<CodeInstruction>()
        }).ToList();

        private static CodeInstruction Call(Type type, string name) => new(OpCodes.Call, type.GetMethod(name, Methods)!);
    }
}
