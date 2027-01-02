using System;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Applies this mod's translated name and description to the native Mods screen.</summary>
public static class ModMenuLocalization
{
    private const string ModId = "digital_storage";

    /// <summary>Updates this mod's translated name in a Mods screen row.</summary>
    public static void LocalizeRow(ModElement element, string modId, string fallbackName)
    {
        if (element == null || !string.Equals(modId, ModId, StringComparison.Ordinal)) return;
        var localizedName = Resolve("mod_menu_name", fallbackName);
        ScriptFontSwap.Apply(element.modNameTMP, localizedName);
    }

    /// <summary>Updates this mod's translated name and description in the Mods screen details.</summary>
    public static void LocalizeDetails(LoadedMod mod, CustomUIWindow window)
    {
        if (mod?.Manifest == null || window == null || !string.Equals(mod.Manifest.ID, ModId, StringComparison.Ordinal)) return;

        var name = window.Get("detail_name");
        if (name != null)
            ScriptFontSwap.Apply(name.text, Resolve("mod_menu_name", mod.Manifest.Name));

        var description = window.Get("detail_description");
        if (description != null)
            ScriptFontSwap.Apply(description.text, Resolve("mod_menu_description", mod.Manifest.Description));
    }

    /// <summary>Replaces this mod's native item source label with its translated name.</summary>
    public static string? LocalizeItemSource(GameItem item, string? fallbackName)
    {
        if (item == null || !string.Equals(NativeItemSource.ModIdOf(item), ModId, StringComparison.Ordinal)) return fallbackName;
        return Resolve("mod_menu_name", fallbackName ?? ModId);
    }

    private static string Resolve(string key, string? fallback)
    {
        try
        {
            var localized = ModHelper.GetLocalized(ModId, key);
            return string.Equals(localized, key, StringComparison.Ordinal) ? fallback ?? ModId : localized;
        }
        catch
        {
            return fallback ?? ModId;
        }
    }
}
