using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Observes native item mutations. Each signal is its own group, so a build
/// missing one member loses only that signal. Without a signal, a change to a stored item is still found when the root
/// is about to leave storage, at the cost of one failed transfer.
/// </summary>
internal static class StoredItemChangePatches
{
    /// <summary>Features, string-keyed tags and lore.</summary>
    internal static GamePatchGroup Group() => new(GameFeature.StoredItemChanges, GamePatchTier.Enhancement,
        new GamePatch("GameItem.AddItemFeature",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.AddItemFeature), new[] { typeof(ItemFeature) }),
            prefix: Method(nameof(FeaturesBefore)), postfix: Method(nameof(FeaturesAfter))),
        new GamePatch("GameItem.RemoveItemFeature",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.RemoveItemFeature), new[] { typeof(ItemFeature) }),
            prefix: Method(nameof(FeaturesBefore)), postfix: Method(nameof(FeaturesAfter))),
        new GamePatch("GameItem.RemoveItemFeatureByID",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.RemoveItemFeatureByID), new[] { typeof(string) }),
            prefix: Method(nameof(FeaturesBefore)), postfix: Method(nameof(FeaturesAfter))),
        new GamePatch("GameItem.RemoveTemporaryClientFeature",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.RemoveTemporaryClientFeature), System.Type.EmptyTypes),
            prefix: Method(nameof(FeaturesBefore)), postfix: Method(nameof(FeaturesAfter))),
        new GamePatch("GameItem.ModifyTag",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.ModifyTag),
                new[] { typeof(string), typeof(System.Action<TagState>), typeof(bool) }),
            prefix: Method(nameof(TagModifying)), postfix: Method(nameof(TagModified))),
        new GamePatch("GameItem.EnableTag",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.EnableTag), new[] { typeof(string), typeof(bool) }),
            postfix: Method(nameof(TagToggled))),
        new GamePatch("GameItem.DisableTag",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.DisableTag), new[] { typeof(string), typeof(bool) }),
            postfix: Method(nameof(TagToggled))),
        new GamePatch("GameItem.shortDescription",
            () => AccessTools.PropertySetter(typeof(GameItem), nameof(GameItem.shortDescription)),
            prefix: Method(nameof(LoreBefore)), postfix: Method(nameof(LoreAfter))),
        new GamePatch("GameItem.flavorText",
            () => AccessTools.PropertySetter(typeof(GameItem), nameof(GameItem.flavorText)),
            prefix: Method(nameof(FlavorBefore)), postfix: Method(nameof(FlavorAfter))));

    /// <summary>
    /// Enum-keyed tags. The generic tag members cannot be patched for every enum, so the group pairs the private
    /// non-generic step they share on the item's tag set with the shape validation they end with.
    /// </summary>
    internal static GamePatchGroup EnumTagGroup() => new(GameFeature.StoredEnumTagChanges, GamePatchTier.Enhancement,
        new GamePatch("TagSystem.InitTagEnum",
            () => AccessTools.Method(typeof(TagSystem), "InitTagEnum", new[] { typeof(string), typeof(string) }),
            postfix: Method(nameof(EnumTagTouched))),
        new GamePatch("GameItem.ValidateShapeState",
            () => AccessTools.Method(typeof(GameItem), nameof(GameItem.ValidateShapeState), System.Type.EmptyTypes),
            postfix: Method(nameof(ShapeStateValidated))));

    /// <summary>
    /// Unit counts. <c>SetUnitCount</c>, <c>SetAmount</c> and <c>SetStack</c> all write through the setter. The setter
    /// is tiny, so callers the runtime inlined it into may skip the patch.
    /// </summary>
    internal static GamePatchGroup AmountGroup() => new(GameFeature.StoredAmountChanges, GamePatchTier.Enhancement,
        new GamePatch("GameItem.unitCount",
            () => AccessTools.PropertySetter(typeof(GameItem), nameof(GameItem.unitCount)),
            prefix: Method(nameof(UnitCountBefore)), postfix: Method(nameof(UnitCountAfter))));

    private static System.Reflection.MethodInfo Method(string name) =>
        AccessTools.Method(typeof(StoredItemChangePatches), name);

    private static void FeaturesBefore(GameItem __instance, out int __state)
    {
        __state = __instance.itemFeatures?.Count ?? -1;
        StoredItemReadScope.Changing(__instance);
    }

    private static void FeaturesAfter(GameItem __instance, int __state)
    {
        if ((__instance.itemFeatures?.Count ?? -1) != __state)
            StoredItemChangePipeline.Report(__instance, restorable: true);
    }

    private static void TagModifying(GameItem __instance, string? tagName, out int? __state) =>
        __state = NativeItemTagHooks.FluidBefore(__instance, tagName);

    private static void TagModified(GameItem __instance, string? tagName, System.Action<TagState>? action, int? __state)
    {
        if (action == null) return;
        NativeItemTagHooks.TagWritten(__instance);
        NativeItemTagHooks.FluidAfter(__instance, tagName, __state);
    }

    private static void TagToggled(GameItem __instance, bool __result)
    {
        if (__result) NativeItemTagHooks.TagWritten(__instance);
    }

    private static void EnumTagTouched(TagSystem __instance) => NativeItemTagHooks.EnumTagTouched(__instance);

    private static void ShapeStateValidated(GameItem __instance) => NativeItemTagHooks.ShapeStateValidated(__instance);

    // Every item in the game writes its count through here; an unchanged value is dropped before any lookup.
    private static void UnitCountBefore(GameItem __instance, out int __state) => __state = __instance.unitCount;

    private static void UnitCountAfter(GameItem __instance, int __state)
    {
        if (__instance.unitCount != __state) StoredItemChangePipeline.ReportUnitCount(__instance);
    }

    private static void LoreBefore(GameItem __instance, out string __state)
    {
        __state = __instance.shortDescription;
        StoredItemReadScope.Changing(__instance);
    }

    private static void LoreAfter(GameItem __instance, string __state)
    {
        if (!string.Equals(__instance.shortDescription, __state, System.StringComparison.Ordinal))
            StoredItemChangePipeline.Report(__instance, restorable: true);
    }

    private static void FlavorBefore(GameItem __instance, out string __state)
    {
        __state = __instance.flavorText;
        StoredItemReadScope.Changing(__instance);
    }

    private static void FlavorAfter(GameItem __instance, string __state)
    {
        if (!string.Equals(__instance.flavorText, __state, System.StringComparison.Ordinal))
            StoredItemChangePipeline.Report(__instance, restorable: true);
    }
}
