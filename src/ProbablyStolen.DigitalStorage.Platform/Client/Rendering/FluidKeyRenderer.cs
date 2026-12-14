using System;
using System.Collections.Generic;
using System.Globalization;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rendering;

/// <summary>
/// Draws a bucket as a droplet tinted with its display color. The color travels in the entry's sprite key so a color
/// change redraws the card.
/// </summary>
internal sealed class FluidKeyRenderer : IKeyRenderer
{
    /// <summary>The sprite key prefix of bucket entries; the display color follows as six hex digits.</summary>
    internal const string SpritePrefix = "digital_storage.fluid#";

    /// <summary>The grey droplet the color multiplies.</summary>
    internal const string FillKey = "slot_fluid_fill";

    private readonly Func<string, Sprite?> _sprite;

    /// <summary>Creates the renderer over the mod's interface sprites.</summary>
    internal FluidKeyRenderer(Func<string, Sprite?> sprite) => _sprite = sprite ?? throw new ArgumentNullException(nameof(sprite));

    /// <summary>Gets the sprite key a bucket entry of this color carries.</summary>
    internal static string SpriteKeyOf(int rgb) => SpritePrefix + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    /// <summary>Reads the display color from a bucket entry's sprite key.</summary>
    internal static bool TryReadColor(string spriteKey, out Color color)
    {
        color = Color.white;
        if (spriteKey == null || !spriteKey.StartsWith(SpritePrefix, StringComparison.Ordinal) ||
            !int.TryParse(spriteKey.Substring(SpritePrefix.Length), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return false;
        color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        return true;
    }

    /// <inheritdoc />
    public bool Handles(Key key) => KeyType.Fluids().Contains(key);

    /// <inheritdoc />
    public ItemPicture Picture(TerminalEntry entry)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));
        TryReadColor(entry.SpriteKey, out var color);
        return Picture(_sprite, color);
    }

    /// <summary>Draws a droplet of a 24-bit RGB color, as a rule slot of that color shows in the partition grid.</summary>
    internal static ItemPicture Picture(Func<string, Sprite?> sprite, int rgb)
    {
        if (sprite == null) throw new ArgumentNullException(nameof(sprite));
        return Picture(sprite, new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255));
    }

    private static ItemPicture Picture(Func<string, Sprite?> sprite, Color color)
    {
        if (sprite(FillKey) is not { } fill) return new ItemPicture(null, null);
        var layers = new List<NativeItemView.Layer>(1)
        {
            new(fill, color, Vector2.zero, Vector2.one, Quaternion.identity, false, false)
        };
        return new ItemPicture(new NativeItemView.Picture(layers, complete: true), null);
    }
}
