using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>The catalog from which to resolve a sprite.</summary>
public enum BusSpriteKind : byte
{
    /// <summary>A native atlas path.</summary>
    Atlas,
    /// <summary>A loaded mod's public sprite catalog.</summary>
    Mod,
}

/// <summary>A stable key in a sprite catalog.</summary>
public readonly struct BusSpriteReference
{
    /// <summary>Identifies a sprite by catalog kind, scope and key.</summary>
    public BusSpriteReference(BusSpriteKind kind, string scope, string key)
    {
        Kind = kind;
        Scope = scope;
        Key = key;
    }

    /// <summary>Gets the catalog kind.</summary>
    public BusSpriteKind Kind { get; }
    /// <summary>Gets the atlas path or mod ID.</summary>
    public string Scope { get; }
    /// <summary>Gets the original catalog key.</summary>
    public string Key { get; }

    internal bool IsValid => Kind is BusSpriteKind.Atlas or BusSpriteKind.Mod && Valid(Scope) && Valid(Key) &&
        (Kind != BusSpriteKind.Atlas || IsAtlasPath(Scope));

    private static bool Valid(string? part) => !string.IsNullOrWhiteSpace(part) && part!.Length <= 1024 && !part.Any(char.IsControl);

    private static bool IsAtlasPath(string path) => !path.Contains('\\') && !path.Contains(':') &&
        path.Split('/').All(segment => segment is not ("" or "." or ".."));
}

/// <summary>One sprite in the upright item picture.</summary>
public readonly struct BusAppearanceLayer
{
    /// <summary>Creates a layer for validation by the snapshot factory.</summary>
    public BusAppearanceLayer(BusSpriteReference sprite, float x, float y, float width, float height,
        float rotation, bool flipX, bool flipY, float red, float green, float blue, float alpha)
    {
        Sprite = sprite;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Rotation = rotation;
        FlipX = flipX;
        FlipY = flipY;
        Red = red;
        Green = green;
        Blue = blue;
        Alpha = alpha;
    }

    /// <summary>Gets the sprite reference.</summary>
    public BusSpriteReference Sprite { get; }
    /// <summary>Gets the horizontal center in item render coordinates.</summary>
    public float X { get; }
    /// <summary>Gets the vertical center in item render coordinates.</summary>
    public float Y { get; }
    /// <summary>Gets the width before rotation.</summary>
    public float Width { get; }
    /// <summary>Gets the height before rotation.</summary>
    public float Height { get; }
    /// <summary>Gets the angle in degrees about the layer center.</summary>
    public float Rotation { get; }
    /// <summary>Gets whether to mirror the sprite horizontally before rotation.</summary>
    public bool FlipX { get; }
    /// <summary>Gets whether to mirror the sprite vertically before rotation.</summary>
    public bool FlipY { get; }
    /// <summary>Gets the red tint channel.</summary>
    public float Red { get; }
    /// <summary>Gets the green tint channel.</summary>
    public float Green { get; }
    /// <summary>Gets the blue tint channel.</summary>
    public float Blue { get; }
    /// <summary>Gets the layer opacity.</summary>
    public float Alpha { get; }

    internal bool IsValid => Sprite.IsValid && Math.Abs(X) <= 32768 && Math.Abs(Y) <= 32768 &&
        Width >= 0.01f && Width <= 32768 && Height >= 0.01f && Height <= 32768 && Rotation >= 0 && Rotation < 360 &&
        Channel(Red) && Channel(Green) && Channel(Blue) && Channel(Alpha) && Alpha > 0;

    private static bool Channel(float value) => value >= 0 && value <= 1;
}

/// <summary>Ordered, engine independent picture of a bus connection or rule slot.</summary>
public sealed class BusSlotAppearance
{
    /// <summary>The maximum number of ordered layers.</summary>
    public const int MaximumLayers = 32;
    /// <summary>The maximum byte length of the encoded ASCII field.</summary>
    public const int MaximumFieldLength = 16 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private BusSlotAppearance(BusAppearanceLayer[] layers, BusSpriteReference? fallback, string field)
    {
        Layers = Array.AsReadOnly(layers);
        Fallback = fallback;
        Field = field;
    }

    /// <summary>Gets the layers in back-to-front order.</summary>
    public IReadOnlyList<BusAppearanceLayer> Layers { get; }
    /// <summary>Gets the optional base sprite used if any layer is unavailable.</summary>
    public BusSpriteReference? Fallback { get; }
    internal string Field { get; }

    /// <summary>Copies the layers and returns null if the result cannot be stored safely.</summary>
    public static BusSlotAppearance? Create(IEnumerable<BusAppearanceLayer> layers, BusSpriteReference? fallback = null) =>
        Create(layers, fallback, allowBaseOnly: false);

    internal static BusSlotAppearance? FromBaseSprite(BusSpriteReference fallback) =>
        Create(Array.Empty<BusAppearanceLayer>(), fallback, allowBaseOnly: true);

    private static BusSlotAppearance? Create(IEnumerable<BusAppearanceLayer> layers, BusSpriteReference? fallback, bool allowBaseOnly)
    {
        var ordered = layers.Take(MaximumLayers + 1).ToArray();
        if ((ordered.Length == 0 && (!allowBaseOnly || fallback == null)) || ordered.Length > MaximumLayers || ordered.Any(layer => !layer.IsValid) ||
            fallback is { IsValid: false } || (ordered.Length != 0 && !HasSafeBounds(ordered))) return null;
        try
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes, Utf8);
            writer.Write((byte)ordered.Length);
            writer.Write(fallback.HasValue);
            if (fallback is { } sprite) WriteSprite(writer, sprite);
            foreach (var layer in ordered)
            {
                WriteSprite(writer, layer.Sprite);
                writer.Write(layer.X);
                writer.Write(layer.Y);
                writer.Write(layer.Width);
                writer.Write(layer.Height);
                writer.Write(layer.Rotation);
                writer.Write(layer.FlipX);
                writer.Write(layer.FlipY);
                writer.Write(layer.Red);
                writer.Write(layer.Green);
                writer.Write(layer.Blue);
                writer.Write(layer.Alpha);
            }
            var field = Convert.ToBase64String(bytes.ToArray());
            return field.Length <= MaximumFieldLength ? new BusSlotAppearance(ordered, fallback, field) : null;
        }
        catch (EncoderFallbackException) { return null; }
    }

    internal static BusSlotAppearance? Decode(string field, bool allowBaseOnly = false)
    {
        if (field.Length > MaximumFieldLength) return null;
        try
        {
            using var bytes = new MemoryStream(Convert.FromBase64String(field));
            using var reader = new BinaryReader(bytes, Utf8);
            var count = reader.ReadByte();
            if (count > MaximumLayers || (!allowBaseOnly && count == 0)) return null;
            BusSpriteReference? fallback = reader.ReadBoolean() ? ReadSprite(reader) : null;
            var layers = new BusAppearanceLayer[count];
            for (var index = 0; index < count; index++)
                layers[index] = new BusAppearanceLayer(ReadSprite(reader), reader.ReadSingle(), reader.ReadSingle(),
                    reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadBoolean(), reader.ReadBoolean(),
                    reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var appearance = Create(layers, fallback, allowBaseOnly);
            return appearance?.Field == field ? appearance : null;
        }
        catch (Exception error) when (error is FormatException or IOException or ArgumentException) { return null; }
    }

    private static bool HasSafeBounds(BusAppearanceLayer[] layers)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var layer in layers)
        {
            var radians = layer.Rotation * Math.PI / 180;
            var cos = Math.Abs(Math.Cos(radians));
            var sin = Math.Abs(Math.Sin(radians));
            var halfWidth = (cos * layer.Width + sin * layer.Height) / 2;
            var halfHeight = (sin * layer.Width + cos * layer.Height) / 2;
            minX = Math.Min(minX, layer.X - halfWidth);
            maxX = Math.Max(maxX, layer.X + halfWidth);
            minY = Math.Min(minY, layer.Y - halfHeight);
            maxY = Math.Max(maxY, layer.Y + halfHeight);
        }
        var width = maxX - minX;
        var height = maxY - minY;
        // The fitted frame divides by both extents. Reject near-lines with extreme normalized positions or sizes.
        return width >= 0.01 && height >= 0.01 && Math.Max(width, height) <= Math.Min(width, height) * 1024;
    }

    private static void WriteSprite(BinaryWriter writer, BusSpriteReference sprite)
    {
        writer.Write((byte)sprite.Kind);
        writer.Write(sprite.Scope);
        writer.Write(sprite.Key);
    }

    private static BusSpriteReference ReadSprite(BinaryReader reader) =>
        new((BusSpriteKind)reader.ReadByte(), reader.ReadString(), reader.ReadString());
}
