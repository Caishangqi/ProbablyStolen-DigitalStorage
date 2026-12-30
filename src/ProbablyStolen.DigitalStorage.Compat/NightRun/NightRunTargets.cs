using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

internal sealed class NightRunTargets
{
    internal MethodInfo InMain { get; private set; } = null!;
    internal MethodInfo Remember { get; private set; } = null!;
    internal MethodInfo Forget { get; private set; } = null!;
    internal MethodInfo EndTrip { get; private set; } = null!;
    internal MethodInfo Clear { get; private set; } = null!;
    internal MethodInfo TryOrigin { get; private set; } = null!;
    internal MethodInfo NativeOrigin { get; private set; } = null!;
    internal MethodInfo TryPlaceAt { get; private set; } = null!;
    internal MethodInfo Send { get; private set; } = null!;
    internal MethodInfo TrySpot { get; private set; } = null!;
    internal MethodInfo Note { get; private set; } = null!;
    internal MethodInfo Restore { get; private set; } = null!;
    internal MethodInfo ShelfIsOpen { get; private set; } = null!;
    internal MethodInfo InContainerGrid { get; private set; } = null!;

    private NightRunTargets() { }

    internal static NightRunTargets? Resolve(Func<MethodBase, IReadOnlyList<CodeInstruction>> read, out string failure)
    {
        failure = "nightrun_target_signature";
        var home = AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.HomeReturn"));
        var hands = AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.HomeReturn+Hands"));
        var shelf = AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.StoreShelf"));
        var bridge = AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.GameBridge"));
        var ground = AccessTools.GetDeclaredMethods(AccessTools.TypeByName("NightRun.RunSession+RoomGround"));
        var firstTry = AccessTools.TypeByName("NightRun.HomeReturn+FirstTry");
        var kind = AccessTools.TypeByName("NightRun.Rules.HomeKind");
        var route = AccessTools.TypeByName("NightRun.Rules.HomeRoute");
        var spot = AccessTools.TypeByName("NightRun.Rules.HomeSpot");
        if (firstTry == null || kind == null || route == null || spot == null) return null;

        var text = typeof(string).MakeByRefType();
        var inMain = Find(shelf, "InMain", true, typeof(List<GameItem>), typeof(EmporiumEntry));
        var restore = Find(shelf, "Restore", true, typeof(string), typeof(GameItem));
        var shelfIsOpen = Find(shelf, "get_IsOpen", true, typeof(bool));
        var remember = Find(home, "Remember", true, typeof(void), typeof(GameItem));
        var forget = Find(home, "Forget", true, typeof(void), typeof(GameItem));
        var endTrip = Find(home, "EndTrip", true, typeof(void));
        var clear = Find(home, "Clear", true, typeof(void));
        var origin = Find(home, "TryOrigin", true, typeof(bool), typeof(GameItem), text);
        var nativeOrigin = Find(home, "TryOriginCore", true, typeof(bool), typeof(GameItem), text);
        var place = Find(home, "TryPlaceAt", true, typeof(bool), typeof(GameItem), typeof(GameInventory), typeof(GridShape), typeof(int), typeof(string));
        var send = Find(home, "Send", true, kind, route, typeof(GameItem), typeof(Func<GameItem, bool>), text, firstTry,
            typeof(Action<,>).MakeGenericType(kind, typeof(string)));
        var trySpot = Find(hands, "Try", false, typeof(bool), spot, typeof(GameItem), text);
        var note = Find(hands, "Note", false, typeof(void), typeof(string), kind, typeof(string));
        var inContainerGrid = Find(bridge, "InContainerGrid", true, typeof(bool), typeof(GameItem));
        var restoreGround = Find(ground, "Restore", true, typeof(string), typeof(int));
        var onlyGridsUp = Find(ground, "OnlyGridsUp", true, typeof(bool), typeof(GameItem), typeof(GameItem));
        var acceptAll = NightRunPatches.NativeAcceptAll;
        var moveToGround = NightRunPatches.NativeMoveToGround;
        if (inMain == null || restore == null || shelfIsOpen == null || remember == null || forget == null || endTrip == null ||
            clear == null || origin == null || nativeOrigin == null || place == null || send == null || trySpot == null || note == null ||
            inContainerGrid == null || restoreGround == null || onlyGridsUp == null ||
            !MemberBinding.Matches(acceptAll, true, typeof(int), typeof(GraphNodeStorage), typeof(GameItem), typeof(int)) ||
            !MemberBinding.Matches(moveToGround, true, typeof(void), typeof(GameItem))) return null;

        failure = "nightrun_origin_calls";
        if (SingleCall(read(origin), nativeOrigin) < 0 || SingleCall(read(nativeOrigin), acceptAll!) < 0 ||
            SingleCall(read(nativeOrigin), place) < 0) return null;

        failure = "nightrun_fallback_calls";
        if (SingleCall(read(restore), send) < 0 || SingleCall(read(restore), moveToGround!) < 0) return null;

        failure = "nightrun_ground_loss_calls";
        if (!Calls(read(restoreGround), inContainerGrid) || !Calls(read(onlyGridsUp), inContainerGrid)) return null;

        failure = string.Empty;
        return new NightRunTargets
        {
            InMain = inMain,
            Remember = remember,
            Forget = forget,
            EndTrip = endTrip,
            Clear = clear,
            TryOrigin = origin,
            NativeOrigin = nativeOrigin,
            TryPlaceAt = place,
            Send = send,
            TrySpot = trySpot,
            Note = note,
            Restore = restore,
            ShelfIsOpen = shelfIsOpen,
            InContainerGrid = inContainerGrid
        };
    }

    internal static int SingleCall(IReadOnlyList<CodeInstruction> codes, MethodInfo target)
    {
        var index = -1;
        for (var current = 0; current < codes.Count; current++)
        {
            if (!IsCall(codes[current], target)) continue;
            if (index >= 0) return -1;
            index = current;
        }
        return index;
    }

    private static bool Calls(IEnumerable<CodeInstruction> codes, MethodInfo target) => codes.Any(code => IsCall(code, target));

    private static bool IsCall(CodeInstruction code, MethodInfo target) =>
        (code.opcode == OpCodes.Call || code.opcode == OpCodes.Callvirt) && Equals(code.operand, target);

    private static MethodInfo? Find(IEnumerable<MethodInfo> methods, string name, bool isStatic, Type returns, params Type[] parameters)
    {
        var matching = methods.Where(method => method.Name == name && MemberBinding.Matches(method, isStatic, returns, parameters)).ToArray();
        return matching.Length == 1 ? matching[0] : null;
    }
}
