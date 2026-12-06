using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Routes drops on a terminal icon to storage and keeps direct inventory drops on the native path.
/// </summary>
internal static class TerminalSingleDropPatches
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.TerminalSingleDrop, GamePatchTier.Core,
        new GamePatch("ItemMouseDragHandler.EndDrag", () => AccessTools.Method(typeof(ItemMouseDragHandler), "EndDrag"),
            prefix: AccessTools.Method(typeof(TerminalSingleDropPatches), nameof(EndDragPrefix)),
            postfix: AccessTools.Method(typeof(TerminalSingleDropPatches), nameof(EndDragPostfix)),
            transpiler: AccessTools.Method(typeof(TerminalSingleDropPatches), nameof(RouteItemInsertions))),
        new GamePatch("ItemMouseDragHandler.Drag",
            () => AccessTools.Method(typeof(ItemMouseDragHandler), "Drag", new[] { typeof(Vector3) }),
            postfix: AccessTools.Method(typeof(TerminalSingleDropPatches), nameof(DragPostfix)),
            transpiler: AccessTools.Method(typeof(TerminalSingleDropPatches), nameof(RouteItemInsertions))))
        .Requires("ItemMouseDragHandler.currentRemove",
            () => AccessTools.Field(typeof(ItemMouseDragHandler), "currentRemove")?.FieldType == typeof(int))
        .Requires("ItemMouseDragHandler.lastItem",
            () => AccessTools.Field(typeof(ItemMouseDragHandler), "lastItem")?.FieldType == typeof(GameItem))
        .Requires("ItemMouseDragHandler.lastInventory",
            () => AccessTools.Field(typeof(ItemMouseDragHandler), "lastInventory")?.FieldType == typeof(GameInventory))
        .Requires("ItemMouseDragHandler.lastSlot",
            () => AccessTools.Field(typeof(ItemMouseDragHandler), "lastSlot")?.FieldType == typeof(SlotMarker))
        .Requires("ItemMouseDragHandler.highlightManager",
            () => AccessTools.Field(typeof(ItemMouseDragHandler), "highlightManager")?.FieldType == typeof(HighlightManager))
        .Requires("InputActionManager.lastMousePosition",
            () => AccessTools.Field(typeof(InputActionManager), "lastMousePosition")?.FieldType == typeof(Vector3));

    private static void EndDragPrefix(ItemMouseDragHandler __instance, bool cancelled, out object? __state) =>
        __state = TerminalItemDropRouter.BeginSingleDrop(__instance, cancelled);

    private static void EndDragPostfix(object? __state) => TerminalItemDropRouter.CompleteDrop(__state);

    private static void DragPostfix(ItemMouseDragHandler __instance) => TerminalItemDropRouter.AfterSingleHover(__instance);

    internal static IEnumerable<CodeInstruction> RouteItemInsertions(IEnumerable<CodeInstruction> instructions)
    {
        // The GameInventory overload also serves explicit module slots, so only replace the GameItem overload.
        var native = AccessTools.Method(typeof(GeneralHelper), nameof(GeneralHelper.MayPlayerInsertInto), new[] { typeof(GameItem) });
        var replacement = AccessTools.Method(typeof(TerminalItemDropRouter), nameof(TerminalItemDropRouter.MayInsertIntoItem));
        if (native == null || replacement == null)
            throw new InvalidOperationException("The native item drop insertion check is unavailable.");

        var found = false;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(native))
            {
                instruction.operand = replacement;
                found = true;
            }
            yield return instruction;
        }

        if (!found) throw new InvalidOperationException("The native drag handler has no item insertion check.");
    }
}
