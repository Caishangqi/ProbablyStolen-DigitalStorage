using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class ModSourceTooltipLocalizationPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.ModSourceTooltip, GamePatchTier.Enhancement,
        new GamePatch("ModSourceHelper.GetItemModName",
            () => AccessTools.Method(typeof(ModSourceHelper), nameof(ModSourceHelper.GetItemModName), new[] { typeof(GameItem) }),
            postfix: AccessTools.Method(typeof(ModSourceTooltipLocalizationPatch), nameof(Postfix))));

    private static void Postfix(GameItem item, ref string? __result) =>
        __result = ModMenuLocalization.LocalizeItemSource(item, __result);
}
