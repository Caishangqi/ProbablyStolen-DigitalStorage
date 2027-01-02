using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Finds the mod that adds an item, in the order the game's tooltip does.</summary>
internal static class NativeItemSource
{
    /// <summary>Gets the id of the mod that adds the item, or null for the game's own items.</summary>
    internal static string? ModIdOf(GameItem item)
    {
        // An explicit source outlives its mod: an item whose mod is not running still names it.
        if (item.IsTag(ModHelper.MOD_ID_TAG))
        {
            var sourceId = item.GetTagReadonly(ModHelper.MOD_ID_TAG).GetString();
            if (!string.IsNullOrEmpty(sourceId)) return sourceId;
        }

        return ModSourceHelper.FindModByDelegate(DirectoryMaster.GetFactory<GameItem>(item.identifier))?.Manifest?.ID;
    }

    /// <summary>Gets the terms the item's mod is searched by; empty for the game's own items.</summary>
    internal static IReadOnlyList<string> SearchNames(GameItem item)
    {
        var modId = ModIdOf(item);
        // The tooltip name may be translated, so the manifest name stays searchable next to it.
        return modId == null
            ? Array.Empty<string>()
            : TerminalSearchMetadata.ModNames(modId,
                new[] { ModSourceHelper.GetItemModName(item), ModSourceHelper.GetModDisplayName(modId) });
    }
}
