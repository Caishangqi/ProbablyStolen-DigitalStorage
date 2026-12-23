using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class ModMenuLocalizationPatch
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.ModMenuLocalization, GamePatchTier.Enhancement,
        new GamePatch("ModElement.Init",
            () => AccessTools.Method(typeof(ModElement), nameof(ModElement.Init), new[] { typeof(string), typeof(string) }),
            postfix: AccessTools.Method(typeof(ModMenuLocalizationPatch), nameof(RowPostfix))));

    private static void RowPostfix(ModElement __instance, string id, string name) =>
        ModMenuLocalization.LocalizeRow(__instance, id, name);
}
