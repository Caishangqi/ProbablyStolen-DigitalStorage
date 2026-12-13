using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Platform.Native;

/// <summary>How a native item can take part in fluid storage.</summary>
internal enum NativeLiquidContainer
{
    /// <summary>Not a liquid container.</summary>
    None,

    /// <summary>An ordinary liquid container the terminal can fill and pour.</summary>
    Usable,

    /// <summary>A wine bottle; the game keeps its own purity rules for it.</summary>
    Wine,

    /// <summary>A container with a filter, which would change what it receives.</summary>
    Filter,

    /// <summary>A dropper, whose drag direction is the opposite of other containers.</summary>
    Dropper,

    /// <summary>A pipette, which the game does not set up as a liquid container.</summary>
    Pipette,
}

/// <summary>
/// Reads and writes the liquid tags of a native container: one microlitre count per liquid, the temperature, and the
/// purity labels. Every member used exists in all supported builds; <see cref="RequiredMembers"/> confirms that at
/// start so a build without them only loses fluid storage.
/// </summary>
internal static class NativeLiquid
{
    private const string ContainerTag = "LIQUID_CONTAINER_TAG";
    private const string CapacityTag = "LIQUID_CONTAINER_CAPACITY";
    private const string TemperatureTag = "CONTAINER_TEMP_TAG";
    private const string StripTestedTag = "STRIP_TESTED_TAG";
    private const string FilterTag = "FILTER_CONTAINER_TAG";
    private const string DropperTag = "LIQUID_CONTAINER_DROPPER_TAG";
    private const string WineTag = "WINE_CONTAINER_TAG";
    private const string PipetteId = "pipette";
    // Liquid builds each part tag as this prefix and the upper-case liquid id.
    private const string PartPrefix = "CURRENT_PART_";

    /// <summary>Gets the members fluid storage calls, with checks the patch installer runs before offering it.</summary>
    internal static IEnumerable<(string Member, Func<bool> Present)> RequiredMembers { get; } = new (string, Func<bool>)[]
    {
        ("Liquid.Liquids", () => AccessTools.Field(typeof(Liquid), "Liquids") != null),
        ("Liquid.currentPart", () => AccessTools.Field(typeof(Liquid), "currentPart") != null),
        ("Liquid.color", () => AccessTools.Field(typeof(Liquid), "color") != null),
        ("Liquid.colorMultiplier", () => AccessTools.Field(typeof(Liquid), "colorMultiplier") != null),
        ("WaterHelper.InitLiquidContainerItem", () => AccessTools.Method(typeof(WaterHelper), "InitLiquidContainerItem") != null),
        ("WaterFeatureHelper.GetWaterFeature", () => AccessTools.Method(typeof(WaterFeatureHelper), "GetWaterFeature") != null),
        ("WaterFeatureHelper.OnLiquidChanged", () => AccessTools.Method(typeof(WaterFeatureHelper), "OnLiquidChanged") != null),
        ("WaterHelper.CanUseWaterContainer", () => AccessTools.Method(typeof(WaterHelper), "CanUseWaterContainer") != null),
        ("WaterHelper.UpdateWaterBottleSound", () => AccessTools.Method(typeof(WaterHelper), "UpdateWaterBottleSound") != null),
        ("SpriteHelper.UpdateWaterContainerSprite", () => AccessTools.Method(typeof(SpriteHelper), "UpdateWaterContainerSprite") != null),
        ("AudioHelper.PourWater", () => AccessTools.Method(typeof(AudioHelper), "PourWater") != null),
        ("GameItem.state", () => AccessTools.Property(typeof(GameItem), "state") != null),
        ("TagSystem.dict", () => AccessTools.Property(typeof(TagSystem), "dict") != null),
        ("GameItem.GetTagReadonly", () => AccessTools.Method(typeof(GameItem), "GetTagReadonly", new[] { typeof(string) }) != null),
        ("GameItem.ModifyTag", () => AccessTools.Method(typeof(GameItem), "ModifyTag",
            new[] { typeof(string), typeof(Action<TagState>), typeof(bool) }) != null),
    };

    /// <summary>Classifies an item.</summary>
    internal static NativeLiquidContainer Classify(GameItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        if (item.identifier == PipetteId) return NativeLiquidContainer.Pipette;
        if (!item.IsTag(ContainerTag)) return NativeLiquidContainer.None;
        if (item.IsTag(WineTag)) return NativeLiquidContainer.Wine;
        if (item.IsTag(FilterTag)) return NativeLiquidContainer.Filter;
        return item.IsTag(DropperTag) ? NativeLiquidContainer.Dropper : NativeLiquidContainer.Usable;
    }

    /// <summary>Gets every liquid the running game knows, in its own order.</summary>
    internal static IEnumerable<FluidKey> Known()
    {
        foreach (var liquid in Liquid.Liquids) yield return FluidKey.Of(liquid.identifier);
    }

    /// <summary>Reads the container's liquids, temperature and purity labels.</summary>
    internal static FluidMixture Read(GameItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        var parts = new List<KeyValuePair<FluidKey, long>>();
        foreach (var liquid in Liquid.Liquids)
        {
            var amount = item.GetTagReadonly(liquid.currentPart).GetInt();
            if (amount != 0) parts.Add(new KeyValuePair<FluidKey, long>(FluidKey.Of(liquid.identifier), amount));
        }

        var mixture = FluidMixture.Of(parts, item.GetTagReadonly(TemperatureTag).GetDouble(), ReadLabels(item));
        return mixture.IsEmpty ? FluidMixture.Empty.WithTemperature(mixture.TemperatureC) : mixture;
    }

    /// <summary>
    /// Gets whether the item's saved state has a liquid amount for a liquid the running game does not define.
    /// <see cref="Read"/> only sees defined liquids, so such an amount would otherwise read as absent.
    /// </summary>
    internal static bool HasUnknownLiquid(GameItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var liquid in Liquid.Liquids) known.Add(liquid.currentPart);
        foreach (var entry in item.state.dict)
            if (entry.Key.StartsWith(PartPrefix, StringComparison.Ordinal) && !known.Contains(entry.Key) &&
                entry.Value != null && entry.Value.GetInt() != 0) return true;
        return false;
    }

    /// <summary>Gets the liquid's name in the game's language, or its id when the running game does not define it.</summary>
    internal static string DisplayName(FluidKey key) =>
        Liquid.LiquidDict.TryGetValue((key ?? throw new ArgumentNullException(nameof(key))).LiquidId, out var liquid) &&
        !string.IsNullOrWhiteSpace(liquid.displayName)
            ? liquid.displayName
            : key.LiquidId;

    /// <summary>Gets the capacity in microlitres.</summary>
    internal static long Capacity(GameItem item) =>
        (item ?? throw new ArgumentNullException(nameof(item))).GetTagReadonly(CapacityTag).GetInt();

    /// <summary>
    /// Writes the whole contents of a usable container and refreshes its purity display, price and sprite the way a
    /// native pour does. Returns false, changing nothing, when the container cannot hold <paramref name="next"/>.
    /// </summary>
    internal static bool Write(GameItem item, FluidMixture next)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        if (next == null) throw new ArgumentNullException(nameof(next));
        if (Classify(item) != NativeLiquidContainer.Usable || next.Total > Capacity(item)) return false;
        foreach (var key in next.Keys)
            if (!Liquid.LiquidDict.ContainsKey(key.LiquidId) || next.Get(key) > int.MaxValue) return false;

        foreach (var liquid in Liquid.Liquids)
        {
            var amount = (int)next.Get(FluidKey.Of(liquid.identifier));
            item.ModifyTag(liquid.currentPart, state => state.Enable().SetInt(amount), skipValidate: true);
        }
        item.ModifyTag(TemperatureTag, state => state.Enable().SetDouble(next.TemperatureC), skipValidate: true);

        var labels = next.Labels;
        var feature = WaterFeatureHelper.GetWaterFeature(item);
        if (labels.ClaimedPurity is { } claimed) feature.customIntValue1 = claimed;
        feature.SetExposed(labels.Exposed);
        // The game's refresh after a liquid change clears the strip test, so the label is put back afterwards.
        WaterFeatureHelper.OnLiquidChanged(item, labels.Exposed);
        if (labels.StripTested) item.EnableTag(StripTestedTag, skipValidate: true);
        else item.DisableTag(StripTestedTag, skipValidate: true);
        item.Validate();
        return true;
    }

    /// <summary>Sets the capacity of an internal bucket, which the player never sees.</summary>
    internal static bool SetCapacity(GameItem bucket, long microlitres)
    {
        if (bucket == null) throw new ArgumentNullException(nameof(bucket));
        if (microlitres < 0 || microlitres > int.MaxValue || microlitres < Read(bucket).Total) return false;
        bucket.ModifyTag(CapacityTag, state => state.Enable().SetInt((int)microlitres), skipValidate: true);
        bucket.Validate();
        return Capacity(bucket) == microlitres;
    }

    /// <summary>Gets the color parts of a mixture, weighted the way the game colors a container.</summary>
    internal static IEnumerable<FluidColorPart> ColorParts(FluidMixture mixture)
    {
        if (mixture == null) throw new ArgumentNullException(nameof(mixture));
        foreach (var key in mixture.Keys)
        {
            Liquid.LiquidDict.TryGetValue(key.LiquidId, out var liquid);
            yield return new FluidColorPart(mixture.Get(key), liquid == null ? null : ParseRgb(liquid.color),
                liquid?.colorMultiplier ?? 1);
        }
    }

    private static FluidLabels ReadLabels(GameItem item)
    {
        var feature = item.FindItemFeatureByCategory("CATEGORY_WATER_PURITY");
        return new FluidLabels(feature?.customIntValue1, feature?.IsExposed() == true, item.IsTag(StripTestedTag));
    }

    private static int? ParseRgb(string? hex) =>
        hex is { Length: 6 } && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? rgb
            : null;
}
