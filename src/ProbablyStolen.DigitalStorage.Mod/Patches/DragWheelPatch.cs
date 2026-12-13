using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Skips the native drag's wheel handling in a frame a sample window or a terminal holding a liquid container claimed
/// the wheel, so scrolling there neither rotates the held item nor changes its quantity, and skips its rotate and flip
/// keys in a frame the terminal claimed a right click to pour (<see cref="DragWheel"/>).
/// </summary>
internal static class DragWheelPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.TerminalSampleWheel, GamePatchTier.Enhancement,
        new GamePatch("ItemMouseDragHandler.OnEventMouseScroll",
            () => AccessTools.Method(typeof(ItemMouseDragHandler), "OnEventMouseScroll", new[] { typeof(Vector2) }),
            prefix: AccessTools.Method(typeof(DragWheelPatch), nameof(Prefix))),
        new GamePatch("ItemMouseDragHandler.OnEventPress",
            () => AccessTools.Method(typeof(ItemMouseDragHandler), "OnEventPress", new[] { typeof(ISet<KeyCode>) }),
            prefix: AccessTools.Method(typeof(DragWheelPatch), nameof(PressPrefix))));

    private static bool Prefix() => !DragWheel.IsClaimed;

    private static bool PressPrefix() => !DragWheel.IsPressClaimed;
}
