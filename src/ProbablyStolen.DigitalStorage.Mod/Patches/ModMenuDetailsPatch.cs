using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Localizes this mod's details in the Mods screen. The game's mod scanner guards <c>ModUIManager</c>: it refuses every
/// AccessTools lookup on it and allows only an attribute patch on <c>ShowMod</c>, so this patch cannot join a
/// <c>GamePatchGroup</c>. The game loader applies it with <c>PatchAll</c> before <c>Init</c>; if the target or the
/// <c>handle</c> field goes missing the whole mod stays off, which the game binding tests check for each build.
/// </summary>
[HarmonyPatch(typeof(ModUIManager), "ShowMod")]
internal static class ModMenuDetailsPatch
{
    [HarmonyPostfix]
    private static void Postfix(LoadedMod mod, CustomUIWindow ___handle) =>
        ModMenuLocalization.LocalizeDetails(mod, ___handle);
}
