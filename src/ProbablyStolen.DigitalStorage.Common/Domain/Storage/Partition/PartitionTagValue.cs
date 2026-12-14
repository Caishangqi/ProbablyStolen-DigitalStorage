using System;
using System.Collections.Generic;
using System.Globalization;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

/// <summary>
/// Projects a recorded root tag for rule matching without changing its canonical identity.
/// </summary>
public static class PartitionTagValue
{
    private const string LiquidContentPrefix = "CURRENT_PART_";

    /// <summary>The value of a tag the identity does not record because it holds only defaults.</summary>
    public const string Default = "none";

    /// <summary>The value of a recorded tag that is switched off.</summary>
    public const string Off = "off";

    /// <summary>The value of a recorded tag that is switched on with no text and a zero number.</summary>
    public const string On = "on";

    internal static AttributeValue Project(string key, CanonicalItemSummary.Tag tag)
    {
        long? number = null;
        if (tag.Enabled)
        {
            if (string.IsNullOrEmpty(tag.ValueString))
            {
                // Liquid.SetIdentifier reserves CURRENT_PART_<id> for integer content, including enabled zero.
                if (tag.ValueInt != 0 || (key.Length > LiquidContentPrefix.Length && key.StartsWith(LiquidContentPrefix, StringComparison.Ordinal)))
                    number = tag.ValueInt;
            }
            else if (tag.ValueInt == 0 && PartitionValue.TryParseNumber(tag.ValueString, out var parsed))
                number = parsed;
        }
        return AttributeValue.OfTag(Of(tag), number);
    }

    /// <summary>Gets the preferred target of a new condition seeded from a tag.</summary>
    public static PartitionValue? SampleTarget(AttributeValue value)
    {
        if (!value.IsKnown) return null;
        if (value.TagNumber is { } number) return PartitionValue.Of(number);
        return string.IsNullOrEmpty(value.Text) ? null : PartitionValue.Of(value.Text!);
    }

    /// <summary>Gets the legacy comparable text of a recorded tag.</summary>
    public static string Of(CanonicalItemSummary.Tag tag)
    {
        if (!tag.Enabled) return Off;
        var parts = new List<string>(2);
        if (!string.IsNullOrEmpty(tag.ValueString)) parts.Add(tag.ValueString!);
        if (tag.ValueInt != 0) parts.Add(tag.ValueInt.ToString(CultureInfo.InvariantCulture));
        return parts.Count == 0 ? On : string.Join(" / ", parts);
    }
}
