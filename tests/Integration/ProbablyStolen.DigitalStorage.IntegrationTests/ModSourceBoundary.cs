using System;
using System.Collections.Generic;

internal sealed class ModManifest
{
    internal string ID = string.Empty;
    internal string Name = string.Empty;
}

internal sealed class LoadedMod
{
    internal ModManifest Manifest = new();
}

internal static class ModSourceHelper
{
    internal static Dictionary<Delegate, LoadedMod> ModsByFactory { get; } = new();
    internal static Func<GameItem, string?>? ItemModName { get; set; }

    internal static LoadedMod? FindModByDelegate(Delegate? handler) =>
        handler != null && ModsByFactory.TryGetValue(handler, out var mod) ? mod : null;

    internal static string? GetItemModName(GameItem item) => ItemModName?.Invoke(item);

    internal static string? GetModDisplayName(string modId)
    {
        foreach (var mod in ModsByFactory.Values)
            if (mod.Manifest.ID == modId) return mod.Manifest.Name;
        return null;
    }
}
