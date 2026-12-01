using System.Collections.Generic;
using System.Globalization;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

/// <summary>
/// The text a root tag condition compares. A tag holds an enabled flag, a text and a whole number; the text names
/// what is set, so two items match exactly when their recorded tags are the same.
/// </summary>
public static class PartitionTagValue
{
    /// <summary>The value of a tag the identity does not record because it holds only defaults.</summary>
    public const string Default = "none";

    /// <summary>The value of a recorded tag that is switched off.</summary>
    public const string Off = "off";

    /// <summary>The value of a recorded tag that is switched on with no text and a zero number.</summary>
    public const string On = "on";

    /// <summary>Gets the comparable text of a recorded tag.</summary>
    public static string Of(CanonicalItemSummary.Tag tag)
    {
        if (!tag.Enabled) return Off;
        var parts = new List<string>(2);
        if (!string.IsNullOrEmpty(tag.ValueString)) parts.Add(tag.ValueString!);
        if (tag.ValueInt != 0) parts.Add(tag.ValueInt.ToString(CultureInfo.InvariantCulture));
        return parts.Count == 0 ? On : string.Join(" / ", parts);
    }
}
