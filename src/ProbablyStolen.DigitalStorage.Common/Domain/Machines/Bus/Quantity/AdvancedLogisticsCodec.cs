using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Records;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>A saved line of quantity limits that cannot be read, and the rule it names if that much is readable.</summary>
internal sealed class UnreadLimits
{
    internal UnreadLimits(string line, string? ruleId) => (Line, RuleId) = (line, ruleId);

    internal string Line { get; }

    internal string? RuleId { get; }

    // Version 0 is never written for readable limits, so the record keeps its rule blocked.
    internal static UnreadLimits Lost(string ruleId) =>
        new(LeafRecord.Of(AdvancedLogisticsCodec.OwnerOf(ruleId), "lost.limits", 0, string.Empty).Line, ruleId);

    internal UnreadLimits ForRule(string ruleId)
    {
        var record = LeafRecord.Parse(Line);
        return new UnreadLimits(LeafRecord.Of(AdvancedLogisticsCodec.OwnerOf(ruleId), record.Kind, record.Version, record.Payload).Line, ruleId);
    }
}

/// <summary>
/// Saves the quantity limits of a bus as one record per rule, owned by the Base64 of its identifier: <c>item.limits</c>
/// or <c>fluid.limits</c>. The payload is source floor, target ceiling, restock threshold and, for items, transfer chunk,
/// each <c>-</c> when not set, <c>?</c> while it waits for a number, or a number without leading zeros; fluid limits are
/// microlitres followed by the units they are shown in, one per limit joined by commas. Reading always succeeds, and a
/// record that cannot be read concerns only its rule.
/// </summary>
public static class AdvancedLogisticsCodec
{
    private const string Header = "bus_limits";
    private const string ItemKind = "item.limits";
    private const string FluidKind = "fluid.limits";
    private const int Version = 1;
    private const string PreviousHeader = "v1";
    private const string PreviousRulePrefix = "rule";
    private const string UnsetToken = "-";
    private const string PendingToken = "?";

    /// <summary>Encodes limits; without any limit only the header is left.</summary>
    public static string Encode(AdvancedLogisticsConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        return LeafRecord.Join(Header, config.Nodes.Select(node =>
        {
            var kinds = Enumerable.Range(0, node.IsFluid ? AdvancedLogisticsNode.FluidKindCount : AdvancedLogisticsNode.KindCount);
            var tokens = kinds.Select(kind => Token(node.Get((QuantityKind)kind)));
            if (node.IsFluid)
                tokens = tokens.Append(string.Join(",", kinds.Select(kind => UnitToken(node.UnitOf((QuantityKind)kind)!.Value))));
            return LeafRecord.Of(OwnerOf(node.RuleId), node.IsFluid ? FluidKind : ItemKind, Version, string.Join("\t", tokens)).Line;
        }).Concat(config.Unread.Select(line => line.Line)));
    }

    /// <summary>Reads saved text; null or empty text means no limits.</summary>
    public static AdvancedLogisticsConfig Decode(string? text) => string.IsNullOrEmpty(text)
        ? AdvancedLogisticsConfig.Empty
        : Read(LeafRecord.Split(Header, text!));

    /// <summary>
    /// Reads the whole-text form saved before limits had records: <c>v1</c>, then
    /// <c>rule TAB ruleId TAB four limits</c> per rule. Each line becomes a record, so damage stays with its rule here too.
    /// </summary>
    public static AdvancedLogisticsConfig DecodePrevious(string? text)
    {
        if (string.IsNullOrEmpty(text)) return AdvancedLogisticsConfig.Empty;
        return Read(LeafRecord.Split(PreviousHeader, text!).Select(record =>
        {
            var fields = record.Line.Split(new[] { '\t' }, 3);
            return fields.Length == 3 && fields[0] == PreviousRulePrefix && RuleOf(fields[1]) != null
                ? LeafRecord.Of(fields[1], ItemKind, Version, fields[2]) : LeafRecord.Parse(record.Line);
        }));
    }

    internal static string OwnerOf(string ruleId) => LeafRecord.EncodeText(ruleId);

    private static AdvancedLogisticsConfig Read(IEnumerable<LeafRecord> records)
    {
        var nodes = new List<AdvancedLogisticsNode>();
        var unread = new List<UnreadLimits>();
        foreach (var group in records.GroupBy(record => record.Owner == null ? null : RuleOf(record.Owner)))
        {
            var lines = group.ToArray();
            // Two records for one rule contradict each other, so neither is used.
            if (group.Key != null && lines.Length == 1 && ReadNode(group.Key, lines[0]) is { } node) nodes.Add(node);
            else unread.AddRange(lines.Select(record => new UnreadLimits(record.Line, group.Key)));
        }

        return AdvancedLogisticsConfig.Of(nodes, unread);
    }

    private static AdvancedLogisticsNode? ReadNode(string ruleId, LeafRecord record)
    {
        if (record.Version != Version || record.Kind != ItemKind && record.Kind != FluidKind) return null;
        var fluid = record.Kind == FluidKind;
        var fields = record.Payload.Split('\t');
        var limits = new QuantityLimit[fluid ? AdvancedLogisticsNode.FluidKindCount : AdvancedLogisticsNode.KindCount];
        if (fields.Length != limits.Length + (fluid ? 1 : 0)) return null;
        for (var kind = 0; kind < limits.Length; kind++)
            if (!TryLimit(fields[kind], fluid ? QuantityLimit.MaxVolume : QuantityLimit.Max, out limits[kind])) return null;
        var node = fluid ? AdvancedLogisticsNode.ForFluid(ruleId, limits[0], limits[1], limits[2])
            : new AdvancedLogisticsNode(ruleId, limits[0], limits[1], limits[2], limits[3]);
        if (fluid)
        {
            var units = fields[limits.Length].Split(',');
            if (units.Length != limits.Length) return null;
            for (var kind = 0; kind < limits.Length; kind++)
            {
                if (!TryUnit(units[kind], out var unit)) return null;
                node = node.With((QuantityKind)kind, unit);
            }
        }

        return node.IsEmpty ? null : node;
    }

    private static string Token(QuantityLimit limit) =>
        limit.Value is { } value ? value.ToString(CultureInfo.InvariantCulture) : limit.IsPending ? PendingToken : UnsetToken;

    private static bool TryLimit(string token, long maximum, out QuantityLimit limit)
    {
        limit = token == PendingToken ? QuantityLimit.Pending : QuantityLimit.Unset;
        if (token is PendingToken or UnsetToken) return true;
        if (!long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > maximum ||
            value.ToString(CultureInfo.InvariantCulture) != token) return false;
        limit = QuantityLimit.OfVolume(value);
        return true;
    }

    private static string UnitToken(FluidVolumeUnit unit) => unit switch
    {
        FluidVolumeUnit.Millilitre => "ml",
        FluidVolumeUnit.Litre => "l",
        FluidVolumeUnit.Microlitre => "ul",
        _ => throw new ArgumentOutOfRangeException(nameof(unit)),
    };

    private static bool TryUnit(string token, out FluidVolumeUnit unit)
    {
        unit = token switch
        {
            "l" => FluidVolumeUnit.Litre,
            "ul" => FluidVolumeUnit.Microlitre,
            _ => FluidVolumeUnit.Millilitre,
        };
        return token is "ml" or "l" or "ul";
    }

    private static string? RuleOf(string owner) =>
        owner != "-" && LeafRecord.TryDecodeText(owner, out var ruleId) && !string.IsNullOrEmpty(ruleId) ? ruleId : null;
}
