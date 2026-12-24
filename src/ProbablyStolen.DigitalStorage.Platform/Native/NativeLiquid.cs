using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;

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
    private const string CapacityTag = NativeLiquidTags.Capacity;
    private const string TemperatureTag = "CONTAINER_TEMP_TAG";
    private const string StripTestedTag = "STRIP_TESTED_TAG";
    private const string FilterTag = "FILTER_CONTAINER_TAG";
    private const string DropperTag = "LIQUID_CONTAINER_DROPPER_TAG";
    private const string WineTag = "WINE_CONTAINER_TAG";
    private const string PipetteId = "pipette";
    // Liquid builds each part tag as this prefix and the upper-case liquid id.
    private const string PartPrefix = NativeLiquidTags.PartPrefix;
    private static readonly ConditionalWeakTable<GameItem, FilterIdentity> FilterIdentities = new();
    private static long _nextFilterIdentity;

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
        ("WaterHelper.GetFilterItem", () => AccessTools.Method(typeof(WaterHelper), "GetFilterItem", new[] { typeof(GameItem) }) != null),
        ("WaterHelper.HandleFilter", () => AccessTools.Method(typeof(WaterHelper), "HandleFilter",
            new[] { typeof(string), typeof(int), typeof(GameItem), typeof(GameItem) }) != null),
        ("DurabilityHelper.GetRealDurability", () => AccessTools.Method(typeof(DurabilityHelper), "GetRealDurability", new[] { typeof(GameItem) }) != null),
        ("DurabilityHelper.GetFakeDurability", () => AccessTools.Method(typeof(DurabilityHelper), "GetFakeDurability", new[] { typeof(GameItem) }) != null),
        ("DurabilityHelper.GetMaxDurability", () => AccessTools.Method(typeof(DurabilityHelper), "GetMaxDurability", new[] { typeof(GameItem) }) != null),
        ("DurabilityHelper.GetDefDurability", () => AccessTools.Method(typeof(DurabilityHelper), "GetDefDurability", new[] { typeof(GameItem) }) != null),
        ("DurabilityHelper.SetDurability", () => AccessTools.Method(typeof(DurabilityHelper), "SetDurability",
            new[] { typeof(GameItem), typeof(int), typeof(int), typeof(int), typeof(int) }) != null),
        ("GameItem.CloneLinked", () => AccessTools.Method(typeof(GameItem), "CloneLinked") != null),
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

    internal static FluidReceivePreview PreviewFilter(GameItem container, FluidMixture incoming)
    {
        if (container == null) throw new ArgumentNullException(nameof(container));
        if (incoming == null) throw new ArgumentNullException(nameof(incoming));
        var filter = WaterHelper.GetFilterItem(container);
        if (filter == null) return new FluidReceivePreview(incoming, string.Empty);
        // The filter only sees liquids the game defines; any other part would vanish from the result unnoticed.
        foreach (var key in incoming.Keys)
            if (!Liquid.LiquidDict.ContainsKey(key.LiquidId))
                throw new InvalidOperationException("The incoming liquid is not one the game defines.");

        // HandleFilter only reads this item's tags and changes durability; CloneLinked provides an isolated tag state.
#pragma warning disable CS0618
        var clone = filter.CloneLinked();
#pragma warning restore CS0618
        var beforeReal = DurabilityHelper.GetRealDurability(filter);
        var beforeFake = DurabilityHelper.GetFakeDurability(filter);
        var parts = new List<KeyValuePair<FluidKey, long>>();
        foreach (var liquid in Liquid.Liquids)
        {
            var key = FluidKey.Of(liquid.identifier);
            var amount = incoming.Get(key);
            if (amount <= 0) continue;
            if (amount > int.MaxValue) throw new InvalidOperationException("Native liquid part exceeds the game amount range.");
            var retained = WaterHelper.HandleFilter(liquid.identifier, (int)amount, null, clone);
            parts.Add(new KeyValuePair<FluidKey, long>(key, retained));
        }

        var afterReal = DurabilityHelper.GetRealDurability(clone);
        var afterFake = DurabilityHelper.GetFakeDurability(clone);
        var token = string.Join("|", filter.identifier,
            filter.GetTagReadonly("FILTER_SIZE_TAG").GetInt().ToString(CultureInfo.InvariantCulture),
            beforeReal.ToString(CultureInfo.InvariantCulture), beforeFake.ToString(CultureInfo.InvariantCulture),
            afterReal.ToString(CultureInfo.InvariantCulture), afterFake.ToString(CultureInfo.InvariantCulture),
            DurabilityHelper.GetMaxDurability(filter).ToString(CultureInfo.InvariantCulture),
            DurabilityHelper.GetDefDurability(filter).ToString(CultureInfo.InvariantCulture),
            FilterIdentityOf(filter).ToString(CultureInfo.InvariantCulture));
        var retainedMixture = FluidMixture.Of(parts, incoming.TemperatureC, incoming.Labels);
        return new FluidReceivePreview(retainedMixture, token);
    }

    internal static bool ApplyFilter(GameItem container, FluidReceivePreview preview)
    {
        if (container == null) throw new ArgumentNullException(nameof(container));
        if (preview == null) throw new ArgumentNullException(nameof(preview));
        var filter = WaterHelper.GetFilterItem(container);
        if (filter == null) return preview.StateToken.Length == 0;
        var state = preview.StateToken.Split('|');
        if (state.Length != 9 || !string.Equals(state[0], filter.identifier, StringComparison.Ordinal) ||
            !int.TryParse(state[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ||
            !int.TryParse(state[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var beforeReal) ||
            !int.TryParse(state[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var beforeFake) ||
            !int.TryParse(state[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var afterReal) ||
            !int.TryParse(state[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var afterFake) ||
            !int.TryParse(state[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var max) ||
            !int.TryParse(state[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out var def) ||
            !long.TryParse(state[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out var filterIdentity) ||
            size != filter.GetTagReadonly("FILTER_SIZE_TAG").GetInt() ||
            FilterIdentityOf(filter) != filterIdentity ||
            DurabilityHelper.GetRealDurability(filter) != beforeReal ||
            DurabilityHelper.GetFakeDurability(filter) != beforeFake ||
            DurabilityHelper.GetMaxDurability(filter) != max || DurabilityHelper.GetDefDurability(filter) != def) return false;
        if (afterReal != beforeReal || afterFake != beforeFake)
            DurabilityHelper.SetDurability(filter, afterReal, afterFake, max, def);
        return DurabilityHelper.GetRealDurability(filter) == afterReal &&
            DurabilityHelper.GetFakeDurability(filter) == afterFake;
    }

    private static long FilterIdentityOf(GameItem item) => FilterIdentities.GetValue(item,
        _ => new FilterIdentity(Interlocked.Increment(ref _nextFilterIdentity))).Id;

    private sealed class FilterIdentity
    {
        internal FilterIdentity(long id) => Id = id;
        internal long Id { get; }
    }

    /// <summary>
    /// Writes the whole contents of a native liquid container and refreshes its purity display. Returns false,
    /// changing nothing, when the container cannot hold <paramref name="next"/>.
    /// </summary>
    internal static bool Write(GameItem item, FluidMixture next)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        if (next == null) throw new ArgumentNullException(nameof(next));
        var kind = Classify(item);
        if (kind != NativeLiquidContainer.Usable && kind != NativeLiquidContainer.Filter || next.Total > Capacity(item)) return false;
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
