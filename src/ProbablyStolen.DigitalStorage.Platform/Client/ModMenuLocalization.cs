using System;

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

    /// <summary>Matches the translated name for this mod in the native Mods screen filter.</summary>
    public static bool MatchesLocalizedName(ModElement element, string filter)
    {
        if (element == null || !string.Equals(element.ModID, ModId, StringComparison.Ordinal) || string.IsNullOrEmpty(filter))
            return false;

        var displayedName = element.modNameTMP == null ? null : element.modNameTMP.text;
        return !string.IsNullOrEmpty(displayedName) && displayedName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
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
        if (item == null || !IsDigitalStorageItem(item)) return fallbackName;
        return Resolve("mod_menu_name", fallbackName ?? ModId);
    }

    private static bool IsDigitalStorageItem(GameItem item)
    {
        if (item.IsTag(ModHelper.MOD_ID_TAG))
        {
            var sourceId = item.GetTagReadonly(ModHelper.MOD_ID_TAG).GetString();
            if (!string.IsNullOrEmpty(sourceId))
                return string.Equals(sourceId, ModId, StringComparison.Ordinal);
        }

        var factory = DirectoryMaster.GetFactory<GameItem>(item.identifier);
        var owner = ModSourceHelper.FindModByDelegate(factory);
        return string.Equals(owner?.Manifest?.ID, ModId, StringComparison.Ordinal);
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
