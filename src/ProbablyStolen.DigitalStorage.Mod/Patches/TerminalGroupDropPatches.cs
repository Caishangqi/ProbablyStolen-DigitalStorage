using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Routes group drops on a terminal icon to storage and previews the operation while the group hovers.
/// </summary>
/// <remarks>
/// Harmony keeps one <c>__state</c> per patch class on a method. <see cref="MachineBayGroupDropPatch"/> also patches
/// <c>EndGroupDrag</c> with its own state, so it stays a separate class. This group is applied first, so its prefix runs
/// first.
/// </remarks>
internal static class TerminalGroupDropPatches
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.TerminalGroupDrop, GamePatchTier.Core,
        new GamePatch("ItemMultiSelectHandler.EndGroupDrag",
            () => AccessTools.Method(typeof(ItemMultiSelectHandler), "EndGroupDrag"),
            prefix: AccessTools.Method(typeof(TerminalGroupDropPatches), nameof(EndGroupDragPrefix)),
            postfix: AccessTools.Method(typeof(TerminalGroupDropPatches), nameof(EndGroupDragPostfix)),
            transpiler: AccessTools.Method(typeof(TerminalSingleDropPatches), nameof(TerminalSingleDropPatches.RouteItemInsertions)),
            finalizer: AccessTools.Method(typeof(TerminalGroupDropPatches), nameof(EndGroupDragFinalizer))),
        new GamePatch("ItemMultiSelectHandler.UpdateDropTarget",
            () => AccessTools.Method(typeof(ItemMultiSelectHandler), "UpdateDropTarget"),
            postfix: AccessTools.Method(typeof(TerminalGroupDropPatches), nameof(UpdateDropTargetPostfix)),
            transpiler: AccessTools.Method(typeof(TerminalSingleDropPatches), nameof(TerminalSingleDropPatches.RouteItemInsertions))),
        new GamePatch("ItemMultiSelectHandler.ClearDropTarget",
            () => AccessTools.Method(typeof(ItemMultiSelectHandler), "ClearDropTarget", Type.EmptyTypes),
            postfix: AccessTools.Method(typeof(TerminalGroupDropPatches), nameof(ClearDropTargetPostfix))))
        .Requires("ItemMultiSelectHandler.selectedItems",
            () => AccessTools.Field(typeof(ItemMultiSelectHandler), "selectedItems")?.FieldType == typeof(List<GameItemElement>))
        .Requires("ItemMultiSelectHandler.dragOffsets",
            () => AccessTools.Field(typeof(ItemMultiSelectHandler), "dragOffsets")?.FieldType ==
                typeof(Dictionary<GameItemElement, Vector2>))
        .Requires("ItemMultiSelectHandler.hoverItem",
            () => AccessTools.Field(typeof(ItemMultiSelectHandler), "hoverItem")?.FieldType == typeof(GameItem))
        .Requires("ItemMultiSelectHandler.hoverHighlightNodes",
            () => AccessTools.Field(typeof(ItemMultiSelectHandler), "hoverHighlightNodes")?.FieldType ==
                typeof(List<TreeNodeRender>));

    private static void EndGroupDragPrefix(ItemMultiSelectHandler __instance, out object? __state) =>
        __state = TerminalItemDropRouter.BeginGroupDrop(__instance);

    private static void EndGroupDragPostfix(object? __state) => TerminalItemDropRouter.CompleteDrop(__state);

    private static Exception? EndGroupDragFinalizer(object? __state, Exception? __exception)
    {
        if (__exception != null)
        {
            if (__state is IDisposable groupScope) groupScope.Dispose();
            TerminalItemDropRouter.ClearGroupHover();
        }
        return __exception;
    }

    private static void UpdateDropTargetPostfix(ItemMultiSelectHandler __instance) =>
        TerminalItemDropRouter.AfterGroupHover(__instance);

    private static void ClearDropTargetPostfix() => TerminalItemDropRouter.ClearGroupHover();
}
