using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class NativeMachinePagePatches
{
    internal static GamePatchGroup Group() => new(GameFeature.NativeMachinePages, GamePatchTier.Core,
        new GamePatch("PixelWindow.Hide", () => AccessTools.Method(typeof(PixelWindow), nameof(PixelWindow.Hide)),
            prefix: AccessTools.Method(typeof(NativeMachinePagePatches), nameof(BeforeHide)),
            postfix: AccessTools.Method(typeof(NativeMachinePagePatches), nameof(Hidden))),
        new GamePatch("GameItem.RememberContentWindowPositionIfMine",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.RememberContentWindowPositionIfMine), new[] { typeof(PixelWindow) }),
            prefix: AccessTools.Method(typeof(NativeMachinePagePatches), nameof(RememberPosition))),
        new GamePatch("WindowsHandler.CloseFirstClosableWindows",
            () => AccessTools.Method(typeof(WindowsHandler), "CloseFirstClosableWindows"),
            prefix: AccessTools.Method(typeof(NativeMachinePagePatches), nameof(BeginEviction)),
            finalizer: AccessTools.Method(typeof(NativeMachinePagePatches), nameof(EndEviction))));

    private static bool _evicting;

    private static void BeginEviction() => _evicting = true;

    private static void EndEviction() => _evicting = false;

    private static bool RememberPosition(PixelWindow window) => NativeMachinePageHost.CanRememberPosition(window);

    private static bool BeforeHide(PixelWindow __instance, ref PixelWindow __result)
    {
        if (!NativeMachinePageHost.HandleBackBeforeHide(__instance, allowBack: !_evicting)) return true;
        __result = __instance;
        return false;
    }

    private static void Hidden(PixelWindow __instance) => NativeMachinePageHost.Hidden(__instance);
}
