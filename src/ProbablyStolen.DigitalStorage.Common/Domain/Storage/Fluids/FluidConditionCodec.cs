using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Text form of a list of fluid conditions, <c>liquid:operator[:threshold[:upper]]</c> joined by commas, shared by cell
/// partitions and bus rules. Liquid ids are percent-encoded.
/// </summary>
internal static class FluidConditionCodec
{
    private static readonly IReadOnlyDictionary<PartitionOperator, string> Tokens = new Dictionary<PartitionOperator, string>
    {
        [PartitionOperator.Contains] = "has",
        [PartitionOperator.NotContains] = "not",
        [PartitionOperator.Gt] = "gt",
        [PartitionOperator.Ge] = "ge",
        [PartitionOperator.Lt] = "lt",
        [PartitionOperator.Le] = "le",
        [PartitionOperator.Range] = "in",
    };

    internal static string Format(IEnumerable<FluidCondition> conditions) => string.Join(",", conditions.Select(FormatOne));

    /// <summary>Reads a list; empty text is an empty list.</summary>
    internal static bool TryParse(string text, out IReadOnlyList<FluidCondition> conditions)
    {
        var list = new List<FluidCondition>();
        conditions = list;
        if (text.Length == 0) return true;
        foreach (var part in text.Split(','))
        {
            if (!TryParseOne(part, out var condition)) return false;
            list.Add(condition!);
        }

        return true;
    }

    internal static string Escape(string text) => Uri.EscapeDataString(text);

    internal static bool TryUnescape(string text, out string? value)
    {
        value = null;
        try
        {
            value = Uri.UnescapeDataString(text);
            return Escape(value) == text;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }

    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    internal static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && Number(value) == text;

    private static string FormatOne(FluidCondition condition)
    {
        var text = Escape(condition.Key.LiquidId) + ":" + Tokens[condition.Operator];
        if (condition.HasThreshold) text += ":" + Number(condition.PartsPerMillion);
        if (condition.Operator == PartitionOperator.Range) text += ":" + Number(condition.UpperPartsPerMillion);
        return text;
    }

    private static bool TryParseOne(string text, out FluidCondition? condition)
    {
        condition = null;
        var parts = text.Split(':');
        if (parts.Length < 2 || !TryUnescape(parts[0], out var liquid) || string.IsNullOrWhiteSpace(liquid)) return false;
        var op = Tokens.FirstOrDefault(pair => pair.Value == parts[1]);
        if (op.Value == null) return false;
        var expected = op.Key == PartitionOperator.Range ? 4 : FluidCondition.HasThresholdFor(op.Key) ? 3 : 2;
        if (parts.Length != expected) return false;
        var lower = 0;
        var upper = 0;
        if (expected >= 3 && !TryNumber(parts[2], out lower)) return false;
        if (expected == 4 && !TryNumber(parts[3], out upper)) return false;
        try
        {
            condition = new FluidCondition(FluidKey.Of(liquid!), op.Key, lower, upper);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
