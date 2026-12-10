using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class NativeMarqueeStartPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.NativeMarqueeStart, GamePatchTier.Enhancement,
        new GamePatch("ItemMultiSelectHandler.OnEventPress marquee start", () => AccessTools.Method(typeof(ItemMultiSelectHandler),
                "OnEventPress", new[] { typeof(ISet<KeyCode>) }),
            transpiler: AccessTools.Method(typeof(NativeMarqueeStartPatch), nameof(GuardBandStart))));

    internal static IEnumerable<CodeInstruction> GuardBandStart(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var surface = AccessTools.Method(typeof(ItemMultiSelectHandler), "IsPointerOverDragSurface", new[] { typeof(Vector2) });
        var calls = code.Select((instruction, index) => (instruction, index))
            .Where(entry => entry.instruction.Calls(surface)).ToArray();
        if (calls.Length != 1 || calls[0].instruction.blocks.Count != 0)
            throw new InvalidOperationException("The native marquee start gate is unavailable or ambiguous.");

        // Keep the original position on the stack for the check after the game's drag-surface check.
        var (call, index) = calls[0];
        var originalCall = new CodeInstruction(call.opcode, call.operand);
        call.opcode = OpCodes.Dup;
        call.operand = null;
        code.Insert(index + 1, originalCall);
        code.Insert(index + 2, new CodeInstruction(OpCodes.Call,
            AccessTools.Method(typeof(NativeMarqueeStartPatch), nameof(BlocksBandStart))));
        return code;
    }

    private static bool BlocksBandStart(Vector2 screenPosition, bool nativeDragSurface) =>
        nativeDragSurface || NativeMarqueeBlocker.BlocksStart(screenPosition);
}
