using System;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class ModMenuLocalizationPatch
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.ModMenuLocalization, GamePatchTier.Enhancement,
        new GamePatch("ModElement.Init",
            () => AccessTools.Method(typeof(ModElement), nameof(ModElement.Init), new[] { typeof(string), typeof(string) }),
            postfix: AccessTools.Method(typeof(ModMenuLocalizationPatch), nameof(RowPostfix))),
        new GamePatch("ModUIManager.ShowMod",
            () => AccessTools.Method(typeof(ModUIManager), "ShowMod", new[] { typeof(LoadedMod) }),
            postfix: AccessTools.Method(typeof(ModMenuLocalizationPatch), nameof(DetailsPostfix))),
        new GamePatch("ModUIManager.Matches",
            () => AccessTools.Method(typeof(ModUIManager), "Matches", new[] { typeof(ModElement) }),
            postfix: AccessTools.Method(typeof(ModMenuLocalizationPatch), nameof(FilterPostfix))))
        .Requires("ModUIManager.handle",
            () => AccessTools.Field(typeof(ModUIManager), "handle")?.FieldType == typeof(CustomUIWindow))
        .Requires("ModUIManager.filter",
            () => AccessTools.Field(typeof(ModUIManager), "filter")?.FieldType == typeof(string));

    private static void RowPostfix(ModElement __instance, string id, string name) =>
        ModMenuLocalization.LocalizeRow(__instance, id, name);

    private static void FilterPostfix(ModElement element, string ___filter, ref bool __result)
    {
        if (!__result)
            __result = ModMenuLocalization.MatchesLocalizedName(element, ___filter);
    }

    private static void DetailsPostfix(LoadedMod mod, CustomUIWindow ___handle) =>
        ModMenuLocalization.LocalizeDetails(mod, ___handle);
}
