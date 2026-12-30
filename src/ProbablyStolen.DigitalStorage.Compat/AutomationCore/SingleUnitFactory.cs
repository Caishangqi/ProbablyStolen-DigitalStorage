using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.AutomationCore;

/// <summary>
/// Creates one detached unit with the full state of a stack. The native split makes a fresh item from its id and loses
/// wine quality, prices and features; storage compares the unit with the stack and refuses it on any difference.
/// </summary>
internal static class SingleUnitFactory
{
    // These fields have no public setter that writes the value unchanged.
    private static readonly FieldInfo?[] FeatureFields = new[]
    {
        "publicDisplay", "actualDisplay", "removedByTool", "valueModifier", "initiallyShown", "isFeatureExposed",
        "isFeatureDiscovered", "usePreExposeValue", "preExposeValueModifier"
    }.Select(name => AccessTools.Field(typeof(ItemFeature), name)).ToArray();

    internal static bool IsAvailable => FeatureFields.All(field => field is { IsStatic: false });

    internal static GameItem Create(GameItem source)
    {
        var unit = DirectoryMaster.Item(source.identifier);
        try
        {
            unit.unitCount = 1;
            unit.state = Copy(source.state);
            unit.modifiedState = Copy(source.modifiedState);
            unit.name = source.name;
            unit.customText = source.customText;
            unit.shortDescription = source.shortDescription;
            unit.longDescription = source.longDescription;
            unit.flavorText = source.flavorText;
            unit.unitValue = source.unitValue;
            unit.unitBaseValue = source.unitBaseValue;
            unit.lateUnitValue = source.lateUnitValue;
            unit.backupUnitValue = source.backupUnitValue;
            unit.itemTypes = new List<string>(source.itemTypes);
            unit.SetSprite(source.spriteAtlasPath, source.spritePath);
            unit.useSpriteFromMod = source.useSpriteFromMod;
            unit.shape = source.shape.Clone();
            unit.modifiedShape = source.modifiedShape.Clone();
            unit.itemFeatures = source.itemFeatures.Select(feature => Copy(feature, unit)).ToList();
            unit.Validate();
            return unit;
        }
        catch
        {
            unit.Destroy();
            throw;
        }
    }

    // The native clone shares its tag values with the original.
    private static TagSystem Copy(TagSystem source)
    {
        var copy = new TagSystem();
        foreach (var pair in source.dict) copy.dict[pair.Key] = pair.Value.Clone();
        return copy;
    }

    private static ItemFeature Copy(ItemFeature source, GameItem owner)
    {
        var copy = new ItemFeature
        {
            identifier = source.identifier,
            category = source.category,
            featureType = source.featureType,
            valueStage = source.valueStage,
            parentItemUniqueId = owner.GetUniqueID(),
            isExposing = source.isExposing,
            fakeCondition = Copy(source.fakeCondition),
            realCondition = Copy(source.realCondition),
            useCondition = source.useCondition,
            isExposable = source.isExposable,
            isPublicHidden = source.isPublicHidden,
            customIntValue1 = source.customIntValue1,
            isDisabled = source.isDisabled,
            isFeatureMatch = source.isFeatureMatch
        };
        // Exposing through the public setter would run the condition's activation action.
        foreach (var field in FeatureFields) field!.SetValue(copy, field.GetValue(source));
        return copy;
    }

    private static ItemCondition? Copy(ItemCondition? source) => source == null ? null : new ItemCondition
    {
        display = source.display,
        identifier = source.identifier,
        modValue = source.modValue,
        modValueDisplay = source.modValueDisplay,
        isTransformative = source.isTransformative,
        category = source.category,
        hiddenAsPublic = source.hiddenAsPublic,
        customValue = source.customValue,
        onActivateActionId = source.onActivateActionId,
        compareValue = source.compareValue
    };
}
