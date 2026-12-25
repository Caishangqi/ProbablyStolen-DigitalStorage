using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Platform.Diagnostics;

/// <summary>
/// Names what differs between two types of the same item, such as <c>unit_value: 5 -&gt; 7</c> or
/// <c>features +some_mod.price</c>, so a log shows which change to a stored item went unnoticed.
/// </summary>
internal sealed class ItemIdentityDifference
{
    private const int MaximumChanges = 64;
    private const int MaximumValueLength = 24;
    private readonly List<string> _changes = new();

    private ItemIdentityDifference()
    {
    }

    /// <summary>Lists the differences, or nothing when either type was not read in full.</summary>
    internal static IReadOnlyList<string> Between(ItemKey expected, ItemKey? actual)
    {
        if (!expected.IsCanonical || actual?.IsCanonical != true || expected.Equals(actual)) return Array.Empty<string>();
        var before = CanonicalIdentityValidator.Decode(expected.CopyCanonicalState(), expected.Identifier);
        var after = CanonicalIdentityValidator.Decode(actual.CopyCanonicalState(), actual.Identifier);
        if (before == null || after == null) return Array.Empty<string>();
        var difference = new ItemIdentityDifference();
        difference.Item("", before, after);
        return difference._changes;
    }

    private void Item(string at, CanonicalIdentityInput before, CanonicalIdentityInput after)
    {
        Value(at + "id", before.Identifier, after.Identifier);
        Value(at + "name", before.Name, after.Name);
        Value(at + "short_description", before.ShortDescription, after.ShortDescription);
        Value(at + "flavor_text", before.FlavorText, after.FlavorText);
        Value(at + "unit_base_value", before.UnitBaseValue, after.UnitBaseValue);
        Value(at + "unit_value", before.UnitValue, after.UnitValue);
        Value(at + "late_unit_value", before.LateUnitValue, after.LateUnitValue);
        Value(at + "backup_unit_value", before.BackupUnitValue, after.BackupUnitValue);
        Value(at + "sprite_atlas", before.SpriteAtlasPath, after.SpriteAtlasPath);
        Value(at + "sprite", before.SpritePath, after.SpritePath);
        Entries(at + "item_types", before.ItemTypes, after.ItemTypes, type => type, (_, _, _) => { });
        Entries(at + "tags", before.Tags, after.Tags, tag => tag.Key, Tag);
        Entries(at + "features", before.Features, after.Features, feature => feature.Identifier, Feature);
        Node(at + "content", before.ContentWindow, after.ContentWindow);
        Node(at + "examine", before.ExamineWindow, after.ExamineWindow);
    }

    // Entries with one name are paired in order. A list holding the same entries in another order is a change too.
    private void Entries<T>(string at, IReadOnlyList<T> before, IReadOnlyList<T> after, Func<T, string> name,
        Action<string, T, T> compare)
    {
        var left = after.GroupBy(name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new Queue<T>(group), StringComparer.Ordinal);
        var same = before.Count == after.Count;
        foreach (var entry in before)
        {
            var id = name(entry);
            if (left.TryGetValue(id, out var matches) && matches.Count > 0) compare($"{at}[{id}]", entry, matches.Dequeue());
            else
            {
                same = false;
                Add($"{at} -{id}");
            }
        }

        foreach (var id in left.SelectMany(pair => pair.Value.Select(_ => pair.Key))) Add($"{at} +{id}");
        if (same && !before.Select(name).SequenceEqual(after.Select(name), StringComparer.Ordinal)) Add($"{at} reordered");
    }

    private void Tag(string at, CanonicalIdentityTag before, CanonicalIdentityTag after)
    {
        Value(at + ".id", before.Identifier, after.Identifier);
        Value(at + ".id_name", before.IdentifierName, after.IdentifierName);
        Value(at + ".enabled", before.Enabled, after.Enabled);
        Value(at + ".string", before.ValueString, after.ValueString);
        Value(at + ".int", before.ValueInt, after.ValueInt);
        Value(at + ".float", BitConverter.Int32BitsToSingle(unchecked((int)before.ValueFloatBits)),
            BitConverter.Int32BitsToSingle(unchecked((int)after.ValueFloatBits)));
        Value(at + ".long", before.ValueLong, after.ValueLong);
        Value(at + ".double", BitConverter.Int64BitsToDouble(unchecked((long)before.ValueDoubleBits)),
            BitConverter.Int64BitsToDouble(unchecked((long)after.ValueDoubleBits)));
        Value(at + ".bool", before.ValueBool, after.ValueBool);
    }

    private void Feature(string at, CanonicalIdentityFeature before, CanonicalIdentityFeature after)
    {
        Value(at + ".category", before.Category, after.Category);
        Value(at + ".type", before.FeatureType, after.FeatureType);
        Value(at + ".stage", before.ValueStage, after.ValueStage);
        Value(at + ".public_display", before.PublicDisplay, after.PublicDisplay);
        Value(at + ".actual_display", before.ActualDisplay, after.ActualDisplay);
        Value(at + ".removed_by", before.RemovedByTool, after.RemovedByTool);
        Value(at + ".modifier", before.ValueModifier, after.ValueModifier);
        Value(at + ".initially_shown", before.InitiallyShown, after.InitiallyShown);
        Value(at + ".exposed", before.IsFeatureExposed, after.IsFeatureExposed);
        Value(at + ".exposing", before.IsExposing, after.IsExposing);
        Value(at + ".discovered", before.IsFeatureDiscovered, after.IsFeatureDiscovered);
        Value(at + ".use_condition", before.UseCondition, after.UseCondition);
        Value(at + ".use_pre_expose", before.UsePreExposeValue, after.UsePreExposeValue);
        Value(at + ".pre_expose_modifier", before.PreExposeValueModifier, after.PreExposeValueModifier);
        Value(at + ".exposable", before.IsExposable, after.IsExposable);
        Value(at + ".public_hidden", before.IsPublicHidden, after.IsPublicHidden);
        Value(at + ".custom", before.CustomIntValue1, after.CustomIntValue1);
        Value(at + ".disabled", before.IsDisabled, after.IsDisabled);
        Value(at + ".match", before.IsFeatureMatch, after.IsFeatureMatch);
        Condition(at + ".fake", before.FakeCondition, after.FakeCondition);
        Condition(at + ".real", before.RealCondition, after.RealCondition);
    }

    private void Condition(string at, CanonicalIdentityCondition? before, CanonicalIdentityCondition? after)
    {
        if (before == null || after == null)
        {
            if (before != null || after != null) Value(at, before?.Identifier ?? "none", after?.Identifier ?? "none");
            return;
        }

        Value(at + ".display", before.Display, after.Display);
        Value(at + ".id", before.Identifier, after.Identifier);
        Value(at + ".modifier", before.ModValue, after.ModValue);
        Value(at + ".modifier_display", before.ModValueDisplay, after.ModValueDisplay);
        Value(at + ".transformative", before.IsTransformative, after.IsTransformative);
        Value(at + ".category", before.Category, after.Category);
        Value(at + ".hidden", before.HiddenAsPublic, after.HiddenAsPublic);
        Value(at + ".custom", before.CustomValue, after.CustomValue);
        Value(at + ".action", before.OnActivateActionId, after.OnActivateActionId);
        Value(at + ".compare", before.CompareValue, after.CompareValue);
    }

    private void Node(string at, CanonicalIdentityNode? before, CanonicalIdentityNode? after)
    {
        if (before == null || after == null || before.Kind != after.Kind)
        {
            if (before != null || after != null) Value(at, Kind(before), Kind(after));
            return;
        }

        Value(at + ".width", before.Width, after.Width);
        Value(at + ".height", before.Height, after.Height);
        Value(at + ".always_stack", before.AlwaysStack, after.AlwaysStack);
        Value(at + ".orientation", before.Orientation, after.Orientation);
        Shape(at + ".shape", before.Shape, after.Shape);
        Value(at + ".nodes", before.Nodes.Count, after.Nodes.Count);
        for (var index = 0; index < Math.Min(before.Nodes.Count, after.Nodes.Count); index++)
            Node($"{at}/{index}", before.Nodes[index], after.Nodes[index]);
        Entries(at + ".items", before.Items, after.Items, child => child.Item.Identifier, Child);
        if (before.SlotItem != null && after.SlotItem != null) Child(at + ".item", before.SlotItem, after.SlotItem);
        else if (before.SlotItem != null || after.SlotItem != null)
            Value(at + ".item", before.SlotItem?.Item.Identifier ?? "none", after.SlotItem?.Item.Identifier ?? "none");
    }

    private void Child(string at, CanonicalIdentityChild before, CanonicalIdentityChild after)
    {
        Value(at + ".units", before.UnitCount, after.UnitCount);
        Shape(at + ".original_shape", before.OriginalShape, after.OriginalShape);
        Shape(at + ".placed_shape", before.ModifiedShape, after.ModifiedShape);
        Item(at + ".", before.Item, after.Item);
    }

    private void Shape(string at, CanonicalIdentityShape? before, CanonicalIdentityShape? after)
    {
        if (before == null || after == null) return;
        Value(at, Describe(before), Describe(after));
        if (before.Outside != after.Outside || !before.CopyMask().SequenceEqual(after.CopyMask())) Add($"{at} mask");
    }

    private static string Describe(CanonicalIdentityShape shape) => string.Format(CultureInfo.InvariantCulture,
        "{0}x{1}@{2},{3} r{4}{5}", shape.Width, shape.Height, shape.MinX, shape.MinY, shape.Orientation, shape.Flipped ? "f" : "");

    private static string Kind(CanonicalIdentityNode? node) => node?.Kind switch
    {
        null => "none",
        1 => "window",
        2 => "grid",
        3 => "scrollable",
        4 => "slot",
        _ => "unknown"
    };

    private void Value<T>(string at, T before, T after)
    {
        if (!EqualityComparer<T>.Default.Equals(before, after)) Add($"{at}: {Text(before)} -> {Text(after)}");
    }

    private void Add(string change)
    {
        if (_changes.Count < MaximumChanges) _changes.Add(change);
    }

    private static string Text<T>(T value)
    {
        if (value == null) return "null";
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        return text.Length <= MaximumValueLength ? text : text.Substring(0, MaximumValueLength) + "...";
    }
}
