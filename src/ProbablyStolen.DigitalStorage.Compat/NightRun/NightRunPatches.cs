using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

internal static class NightRunPatches
{
    private static readonly string ReturnUnconfirmed = new('\0', 1);
    internal static NightRunReturns? Returns { get; set; }
    internal static Func<bool>? ProtectFromGroundLoss { get; set; }
    internal static Action<GameItem>? ForgetNativeOrigin { get; set; }
    internal static Delegate? SendToStore { get; set; }
    internal static Delegate? NoteName { get; set; }
    internal static object? Lost { get; set; }

    internal static void InMainPostfix(List<GameItem> __result) => __result.RemoveAll(item => item != null &&
        !CellPageIdentity.IsPage(item.parentInventory) && CellPageIdentity.IsAtOrUnderPage(item.parentInventory));

    internal static void RememberPostfix(GameItem __0) => Returns?.Remember(__0);
    internal static void ForgetPostfix(GameItem __0) => Returns?.Forget(__0);
    internal static void ClearPostfix() => Returns?.Clear();

    internal static bool TryOriginPrefix(GameItem __0, ref string? __1, ref bool __result)
    {
        var result = Returns?.TryReturn(__0, out __1) ?? NightRunReturns.OriginResult.Native;
        if (result == NightRunReturns.OriginResult.Native) return true;
        __result = result == NightRunReturns.OriginResult.Done;
        if (__result) ForgetNativeOrigin?.Invoke(__0);
        return false;
    }

    internal static bool TryPlaceAtPrefix(GameItem __0, GameInventory __1, ref bool __result)
    {
        if (!BlockNativeMove(__1, __0)) return true;
        __result = false;
        return false;
    }

    internal static bool InContainerGridPrefix(GameItem __0, ref bool __result)
    {
        if (ProtectFromGroundLoss?.Invoke() != true || !CellPageIdentity.IsAtOrUnderPage(__0?.parentInventory)) return true;
        __result = false;
        return false;
    }

    private static bool BlockNativeMove(GameInventory? destination, GameItem? root) =>
        Returns?.IsHeld(root) == true || CellPageIdentity.IsAtOrUnderPage(destination) ||
        CellPageIdentity.IsAtOrUnderPage(root?.parentInventory);

    internal static int GuardedAcceptAll(GraphNodeStorage destination, GameItem root, int amount) =>
        BlockNativeMove(destination as GameInventory, root) ? (amount < 0 ? root?.unitCount ?? 0 : amount) :
        GraphUtils.TryAcceptAll(destination, root, amount);

    internal delegate T SendToStoreCall<T>(GameItem root, Func<GameItem, bool> stillOut, bool allowBag, out string? where);
    internal delegate void NoteNameCall<T>(string name, T kind, string? where);

    // Preserve the caller's no-move branch without scheduling its "lost" notification for an unconfirmed return.
    internal static T GuardedSendToStore<T>(GameItem root, Func<GameItem, bool> stillOut, bool allowBag, out string? where)
    {
        if (!BlockNativeMove(null, root)) return ((SendToStoreCall<T>)SendToStore!)(root, stillOut, allowBag, out where);
        where = ReturnUnconfirmed;
        return (T)Lost!;
    }

    internal static void GuardedNoteName<T>(string name, T kind, string? where)
    {
        if (!ReferenceEquals(where, ReturnUnconfirmed)) ((NoteNameCall<T>)NoteName!)(name, kind, where);
    }

    internal static T GuardedRestoreSendToStore<T>(GameItem root, Func<GameItem, bool> stillOut, bool allowBag, out string? where)
    {
        // Restore has one more move after SendToStore fails. Exit Restore before either move on an uncertain result.
        if (BlockNativeMove(null, root)) throw new RestoreStoppedException();
        return ((SendToStoreCall<T>)SendToStore!)(root, stillOut, allowBag, out where);
    }

    internal static Exception? RestoreFinalizer(Exception? __exception, ref string __result)
    {
        if (__exception is not RestoreStoppedException) return __exception;
        __result = "没放回去";
        return null;
    }

    private sealed class RestoreStoppedException : Exception { }

    internal static MethodInfo? NativeAcceptAll => AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll),
        new[] { typeof(GraphNodeStorage), typeof(GameItem), typeof(int) });

    internal static IEnumerable<CodeInstruction> GuardOriginAccept(IEnumerable<CodeInstruction> instructions) =>
        ReplaceCall(instructions, NativeAcceptAll, AccessTools.Method(typeof(NightRunPatches), nameof(GuardedAcceptAll)));

    internal static IEnumerable<CodeInstruction> GuardMoveFallback(IEnumerable<CodeInstruction> instructions)
    {
        var send = NightRunTargets.SendToStoreTarget() ?? throw new InvalidOperationException("The NightRun store fallback changed.");
        var note = NightRunTargets.NoteNameTarget(send.ReturnType);
        return ReplaceCall(ReplaceCall(instructions, send,
                AccessTools.Method(typeof(NightRunPatches), nameof(GuardedSendToStore)).MakeGenericMethod(send.ReturnType)),
            note, AccessTools.Method(typeof(NightRunPatches), nameof(GuardedNoteName)).MakeGenericMethod(send.ReturnType));
    }

    internal static IEnumerable<CodeInstruction> GuardRestoreFallback(IEnumerable<CodeInstruction> instructions)
    {
        var send = NightRunTargets.SendToStoreTarget() ?? throw new InvalidOperationException("The NightRun store fallback changed.");
        return ReplaceCall(instructions, send,
            AccessTools.Method(typeof(NightRunPatches), nameof(GuardedRestoreSendToStore)).MakeGenericMethod(send.ReturnType));
    }

    private static IEnumerable<CodeInstruction> ReplaceCall(IEnumerable<CodeInstruction> instructions, MethodInfo? target, MethodInfo replacement)
    {
        var codes = instructions.Select(code => new CodeInstruction(code)).ToList();
        var index = target == null ? -1 : NightRunTargets.SingleCall(codes.Select(code => (code.opcode, (object?)code.operand)).ToArray(), target);
        if (index < 0) throw new InvalidOperationException("A NightRun return call changed.");
        codes[index].operand = replacement;
        return codes;
    }
}
