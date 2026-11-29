using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Clears a slot-color tint when the game takes a highlight node back. Native highlight colors only swap sprites, so
/// without this a reused node would keep the tint on later red, green or blue hints. Grid backgrounds also pass
/// through this method with their own transparency, so only images this mod tinted are touched.
/// </summary>
internal static class HighlightTintPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.HighlightTint, GamePatchTier.Enhancement,
        new GamePatch("RenderHandler.SetHighlightColor",
            () => AccessTools.Method(typeof(RenderHandler), nameof(RenderHandler.SetHighlightColor)),
            postfix: AccessTools.Method(typeof(HighlightTintPatch), nameof(Postfix))));

    private static void Postfix(object image) => NativeHighlightTint.OnNativeColor(image);
}
