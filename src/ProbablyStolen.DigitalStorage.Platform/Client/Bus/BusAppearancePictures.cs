using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

internal static class BusAppearancePictures
{
    private static readonly FieldInfo? AtlasCache = typeof(RenderHandler).GetField("atlasCache", BindingFlags.NonPublic | BindingFlags.Static);

    internal static BusSlotAppearance? Capture(ItemPicture? picture) =>
        Capture(picture, BusSlotAppearance.MaximumLayers, BusSlotAppearance.MaximumFieldLength, useBaseOnly: false);

    internal static BusSlotAppearance? CaptureRule(ItemPicture? picture) =>
        Capture(picture, PartitionRule.MaximumIconLayers, PartitionRule.MaximumIconFieldLength, useBaseOnly: true);

    private static BusSlotAppearance? Capture(ItemPicture? picture, int limit, int fieldLimit, bool useBaseOnly)
    {
        if (picture == null) return null;
        try
        {
            var resources = new SpriteCatalog();
            var fallback = resources.Find(picture.Fallback) ?? resources.Find(picture.Layers?.BaseSprite);
            if (picture.Layers is { Complete: true } captured && captured.Layers.Count <= limit &&
                CaptureLayers(captured, resources, fallback) is { } ordered && ordered.Field.Length <= fieldLimit)
                return ordered;

            if (!useBaseOnly || fallback == null) return null;
            var baseIcon = BusSlotAppearance.FromBaseSprite(fallback.Value);
            return baseIcon != null && baseIcon.Field.Length <= fieldLimit ? baseIcon : null;
        }
        catch (Exception error) when (error is ArgumentException or MemberAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private static BusSlotAppearance? CaptureLayers(NativeItemView.Picture captured, SpriteCatalog resources, BusSpriteReference? fallback)
    {
        var layers = new List<BusAppearanceLayer>(captured.Layers.Count);
        foreach (var layer in captured.Layers)
        {
            if (resources.Find(layer.Sprite) is not { } sprite ||
                Vector3.Dot(layer.Rotation * Vector3.forward, Vector3.forward) < 0.99999f) return null;
            var right = layer.Rotation * Vector3.right;
            var rotation = Mathf.Repeat(Mathf.Atan2(right.y, right.x) * Mathf.Rad2Deg, 360f);
            layers.Add(new BusAppearanceLayer(sprite, layer.Centre.x, layer.Centre.y, layer.Size.x, layer.Size.y,
                rotation, layer.FlipX, layer.FlipY, layer.Color.r, layer.Color.g, layer.Color.b, layer.Color.a));
        }

        return BusSlotAppearance.Create(layers, fallback);
    }

    internal static ItemPicture Load(BusSlotAppearance appearance, Sprite placeholder)
    {
        var fallback = appearance.Fallback is { } savedBase ? Resolve(savedBase) : null;
        var layers = new List<NativeItemView.Layer>(appearance.Layers.Count);
        foreach (var layer in appearance.Layers)
        {
            var sprite = Resolve(layer.Sprite);
            if (sprite == null) return new ItemPicture(null, fallback ?? placeholder);
            layers.Add(new NativeItemView.Layer(sprite, new Color(layer.Red, layer.Green, layer.Blue, layer.Alpha),
                new Vector2(layer.X, layer.Y), new Vector2(layer.Width, layer.Height), Quaternion.Euler(0f, 0f, layer.Rotation),
                layer.FlipX, layer.FlipY));
        }
        return new ItemPicture(layers.Count == 0 ? null : new NativeItemView.Picture(layers, complete: true), fallback ?? placeholder);
    }

    private static Sprite? Resolve(BusSpriteReference sprite)
    {
        try
        {
            if (sprite.Kind == BusSpriteKind.Atlas) return RenderHandler.TryLoadFromAtlas(sprite.Scope, sprite.Key);
            var mod = ModLoader.Mods.Find(candidate => candidate.Manifest.ID == sprite.Scope);
            return mod != null && mod.Sprites.TryGetValue(sprite.Key, out var found) ? found : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed class SpriteCatalog
    {
        private readonly Dictionary<string, Dictionary<string, Sprite>>? _atlases =
            AtlasCache is { IsStatic: true } field && field.FieldType == typeof(Dictionary<string, Dictionary<string, Sprite>>)
                ? field.GetValue(null) as Dictionary<string, Dictionary<string, Sprite>> : null;
        private readonly List<LoadedMod> _mods = ModLoader.Mods;

        internal BusSpriteReference? Find(Sprite? sprite)
        {
            if (sprite == null) return null;
            foreach (var mod in _mods.OrderBy(mod => mod.Manifest.ID, StringComparer.Ordinal))
                if (FindKey(mod.Sprites, sprite) is { } modKey)
                    return new BusSpriteReference(BusSpriteKind.Mod, mod.Manifest.ID, modKey);
            if (_atlases != null)
                foreach (var atlas in _atlases.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    if (FindKey(atlas.Value, sprite) is { } atlasKey)
                        return new BusSpriteReference(BusSpriteKind.Atlas, atlas.Key, atlasKey);
            return null;
        }

        // The same sprite can have aliases. Use stable catalog keys, never the mutable Unity object name.
        private static string? FindKey(Dictionary<string, Sprite> sprites, Sprite sprite)
        {
            string? key = null;
            foreach (var pair in sprites)
                if (ReferenceEquals(pair.Value, sprite) && (key == null || StringComparer.Ordinal.Compare(pair.Key, key) < 0))
                    key = pair.Key;
            return key;
        }
    }
}
