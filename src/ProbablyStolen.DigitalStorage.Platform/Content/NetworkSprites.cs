using System;
using System.Collections.Generic;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// Supplies the icons of one Wild network card's upgrades, cut from a 108 × 36 sheet of three 36 × 36 cells.
/// </summary>
internal sealed class NetworkSprites : IDisposable
{
    /// <summary>The sheet of the storage network card.</summary>
    internal const string DigitalSheet = "network_digital";

    /// <summary>The sheet of the logistics card.</summary>
    internal const string LogisticsSheet = "network_digital_logistics";

    /// <summary>The sheet of the fluid operations card.</summary>
    internal const string FluidSheet = "network_digital_fluid";
    private const int IconSize = 36;
    // The first two upgrade tiers use the left and middle cells; the right cell is the third tier.
    private const int IconCount = 3;
    private readonly string _sheet;
    private readonly CategoryLog _log;
    private readonly List<string> _iconKeys = new();
    private readonly List<Sprite> _icons = new();
    private LoadedMod? _mod;

    internal NetworkSprites(string sheet, CategoryLog log)
    {
        _sheet = string.IsNullOrEmpty(sheet) ? throw new ArgumentException("A sheet is required.", nameof(sheet)) : sheet;
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Gets the sprite key of upgrade <paramref name="tier"/> (1-based) of a sheet as <c>AddNetworkUpgrade</c> takes it.</summary>
    internal static string IconKey(string modId, string sheet, int tier) => modId + ":" + IconSpriteName(sheet, tier);

    private static string IconSpriteName(string sheet, int tier) => sheet + "_" + tier;

    /// <summary>
    /// Cuts the upgrade icons out of the shared sheet into this mod's sprites. The sheet texture stays shared, so
    /// the source image is not cropped.
    /// </summary>
    internal void Load(LoadedMod mod)
    {
        ReleaseIcons();
        _mod = mod ?? throw new ArgumentNullException(nameof(mod));
        if (!mod.Sprites.TryGetValue(_sheet, out var sheet) || sheet == null ||
            sheet.texture.width != IconSize * 3 || sheet.texture.height != IconSize)
        {
            _log.Error("network_icons_missing", $"the network icon sheet {_sheet} is missing or not 108x36.");
            return;
        }

        for (var tier = 1; tier <= IconCount; tier++)
        {
            var icon = Sprite.Create(sheet.texture, new Rect((tier - 1) * IconSize, 0, IconSize, IconSize),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            var key = IconSpriteName(_sheet, tier);
            mod.Sprites[key] = icon;
            _iconKeys.Add(key);
            _icons.Add(icon);
        }
    }

    public void Dispose()
    {
        ReleaseIcons();
        _mod = null;
    }

    private void ReleaseIcons()
    {
        for (var index = 0; index < _icons.Count; index++)
        {
            if (_mod != null && _mod.Sprites.TryGetValue(_iconKeys[index], out var present) && present == _icons[index])
                _mod.Sprites.Remove(_iconKeys[index]);
            UnityEngine.Object.Destroy(_icons[index]);
        }

        _icons.Clear();
        _iconKeys.Clear();
    }
}
