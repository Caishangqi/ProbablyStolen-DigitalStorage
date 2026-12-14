using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

/// <summary>One condition a sample item offers, and whether it is suggested when copying the sample's details.</summary>
public sealed class SampleCondition
{
    internal SampleCondition(PartitionCondition condition, bool suggested)
    {
        Condition = condition;
        Suggested = suggested;
    }

    /// <summary>Gets the condition, matching the sample's own value.</summary>
    public PartitionCondition Condition { get; }

    /// <summary>
    /// Gets whether the condition is ticked by default. Attributes a player tells items apart by are; exact numbers,
    /// item types and raw tags would make a rule match too little, so they are not.
    /// </summary>
    public bool Suggested { get; }
}

/// <summary>
/// The conditions that describe a sample item: its identifier, legality, stolen state, heat, visible features, item
/// types and recorded root tags, each set to the sample's own value. A default rule uses only the identifier;
/// copying details or holding Shift during a drop adds more conditions.
/// </summary>
public static class SampleConditions
{
    /// <summary>Lists the conditions of a sample; an identity without recorded details offers only its identifier.</summary>
    public static IReadOnlyList<SampleCondition> For(ItemKey sample, IItemAttributeSource attributes)
    {
        if (sample == null) throw new ArgumentNullException(nameof(sample));
        if (attributes == null) throw new ArgumentNullException(nameof(attributes));
        var result = new List<SampleCondition> { new(ItemCondition(sample), true) };
        var summary = sample.ReadSummary();
        if (summary == null) return result;
        var read = attributes.Read(sample);

        Add(result, read, PartitionFieldRegistry.Legality, suggested: true);
        var stolen = read.Get(PartitionFieldRegistry.Stolen);
        if (stolen.IsKnown)
            result.Add(new SampleCondition(new PartitionCondition(PartitionFieldRegistry.Stolen,
                stolen.Flag ? PartitionOperator.Is : PartitionOperator.IsNot), true));
        foreach (var feature in summary.Features.Where(feature => feature.Exposed && !feature.Disabled &&
                     !string.IsNullOrEmpty(feature.Identifier)))
            result.Add(new SampleCondition(new PartitionCondition(PartitionFieldRegistry.FeatureField(feature.Identifier),
                PartitionOperator.Is), true));

        var heat = read.Get(PartitionFieldRegistry.Heat);
        if (heat.IsKnown)
            result.Add(new SampleCondition(new PartitionCondition(PartitionFieldRegistry.Heat, PartitionOperator.Eq,
                PartitionValue.Of(heat.Number)), false));
        foreach (var type in summary.ItemTypes.Where(type => !string.IsNullOrEmpty(type)).Distinct(StringComparer.Ordinal))
            result.Add(new SampleCondition(new PartitionCondition(PartitionFieldRegistry.Type, PartitionOperator.Contains,
                PartitionValue.Of(type)), false));
        foreach (var tagKey in summary.Tags.Keys.Where(key => !string.IsNullOrEmpty(key)).OrderBy(key => key, StringComparer.Ordinal))
            Add(result, read, PartitionFieldRegistry.TagField(tagKey), suggested: false);
        return result;
    }

    /// <summary>Gets the identifier and every suggested detail of a sample, in list order.</summary>
    public static IReadOnlyList<PartitionCondition> Suggested(ItemKey sample, IItemAttributeSource attributes) =>
        For(sample, attributes).Where(entry => entry.Suggested).Select(entry => entry.Condition).ToArray();

    private static PartitionCondition ItemCondition(ItemKey sample) =>
        new(PartitionFieldRegistry.Item, PartitionOperator.Is, PartitionValue.Of(sample.Identifier));

    private static void Add(List<SampleCondition> result, ItemAttributeSet read, string fieldId, bool suggested)
    {
        var value = read.Get(fieldId);
        var target = PartitionFieldRegistry.IsTag(fieldId)
            ? PartitionTagValue.SampleTarget(value)
            : value.IsKnown && !string.IsNullOrEmpty(value.Text) ? PartitionValue.Of(value.Text!) : null;
        if (target == null) return;
        var op = target.Kind == PartitionValueKind.Number ? PartitionOperator.Eq : PartitionOperator.Is;
        result.Add(new SampleCondition(new PartitionCondition(fieldId, op, target), suggested));
    }
}
