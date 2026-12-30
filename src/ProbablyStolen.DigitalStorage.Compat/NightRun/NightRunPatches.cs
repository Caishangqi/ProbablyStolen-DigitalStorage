using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

internal static class NightRunPatches
{
    // NightRun returns one item at a time, so these only describe the return in progress.
    private static GameItem? _stoppedRoot;
    private static object? _stoppedReturn;

    internal static NightRunReturns? Returns { get; set; }
    internal static Func<bool>? ProtectFromGroundLoss { get; set; }
    internal static Action<GameItem>? ForgetNativeOrigin { get; set; }
    internal static Action<GameItem>? RememberNativeOrigin { get; set; }
    internal static Func<bool>? ShelfIsOpen { get; set; }

    internal static void InMainPostfix(List<GameItem> __result) => __result.RemoveAll(item => item != null &&
        !CellPageIdentity.IsPage(item.parentInventory) && CellPageIdentity.IsAtOrUnderPage(item.parentInventory));

    internal static void RememberPostfix(GameItem __0) => Returns?.Remember(__0);
    internal static void ForgetPostfix(GameItem __0) => Returns?.Forget(__0);

    internal static void ClearPostfix()
    {
        Returns?.Clear();
        SendPrefix();
    }

    internal static bool TryOriginPrefix(GameItem __0, ref string? __1, ref bool __result)
    {
        var result = Returns?.TryReturn(__0, out __1) ?? NightRunReturns.OriginResult.Native;
        if (result == NightRunReturns.OriginResult.Native) return true;
        __result = result == NightRunReturns.OriginResult.Done;
        if (result == NightRunReturns.OriginResult.Stop) _stoppedRoot = __0;
        if (!__result) return false;
        ForgetNativeOrigin?.Invoke(__0);
        // The player can take the item again while the shelf is open, so NightRun has to keep tracking it.
        if (ShelfIsOpen?.Invoke() == true) RememberNativeOrigin?.Invoke(__0);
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

    internal static void SendPrefix() => (_stoppedRoot, _stoppedReturn) = (null, null);

    /// <summary>Keeps an item in place once its digital return stopped, so it is not moved a second time.</summary>
    internal static bool TrySpotPrefix(object __instance, GameItem __1, ref string? __2, ref bool __result)
    {
        if (!IsStopped(__1)) return true;
        _stoppedReturn = __instance;
        __2 = null;
        __result = false;
        return false;
    }

    /// <summary>Skips the "lost" note for a stopped return, because the item is still where it was.</summary>
    internal static bool NotePrefix(object __instance) => !ReferenceEquals(__instance, _stoppedReturn);

    internal static void GuardedMoveToGround(GameItem root)
    {
        if (!IsStopped(root)) ModHelper.MoveItemToAfterhours(root);
    }

    internal static int GuardedAcceptAll(GraphNodeStorage destination, GameItem root, int amount) =>
        BlockNativeMove(destination as GameInventory, root) ? (amount < 0 ? root?.unitCount ?? 0 : amount) :
        GraphUtils.TryAcceptAll(destination, root, amount);

    internal static MethodInfo? NativeAcceptAll => AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll),
        new[] { typeof(GraphNodeStorage), typeof(GameItem), typeof(int) });

    internal static MethodInfo? NativeMoveToGround => AccessTools.Method(typeof(ModHelper), nameof(ModHelper.MoveItemToAfterhours),
        new[] { typeof(GameItem) });

    internal static IEnumerable<CodeInstruction> GuardOriginAccept(IEnumerable<CodeInstruction> instructions) =>
        ReplaceCall(instructions, NativeAcceptAll, AccessTools.Method(typeof(NightRunPatches), nameof(GuardedAcceptAll)));

    internal static IEnumerable<CodeInstruction> GuardRestoreFallback(IEnumerable<CodeInstruction> instructions) =>
        ReplaceCall(instructions, NativeMoveToGround, AccessTools.Method(typeof(NightRunPatches), nameof(GuardedMoveToGround)));

    private static bool IsStopped(GameItem? root) => root is not null && ReferenceEquals(root, _stoppedRoot);

    private static bool BlockNativeMove(GameInventory? destination, GameItem? root) =>
        Returns?.IsHeld(root) == true || CellPageIdentity.IsAtOrUnderPage(destination) ||
        CellPageIdentity.IsAtOrUnderPage(root?.parentInventory);

    private static IEnumerable<CodeInstruction> ReplaceCall(IEnumerable<CodeInstruction> instructions, MethodInfo? target, MethodInfo replacement)
    {
        var codes = instructions.Select(code => new CodeInstruction(code)).ToList();
        var index = target == null ? -1 : NightRunTargets.SingleCall(codes, target);
        if (index < 0) throw new InvalidOperationException("A NightRun return call changed.");
        codes[index].operand = replacement;
        return codes;
    }
}
