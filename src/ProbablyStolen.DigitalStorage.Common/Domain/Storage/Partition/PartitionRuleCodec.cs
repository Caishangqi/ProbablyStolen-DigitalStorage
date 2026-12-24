using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

/// <summary>
/// Encodes partition rules as versioned text. The <c>v1</c> rows are <c>id TAB slot TAB name TAB display TAB conditions</c>.
/// The <c>v2</c> rows append a slot picture field after the conditions. <c>-</c> marks an absent optional field.
/// </summary>
/// <remarks>
/// A condition is <c>field|operator|target|upper</c> with conditions separated by <c>,</c>; a target is empty, <c>t</c>
/// followed by Base64 text, <c>s</c> followed by two or more Base64 texts in ordinal order joined by <c>.</c>, or
/// <c>n</c> followed by an invariant integer. A single text is always written with <c>t</c>, so a rule naming one
/// type reads the same in versions without sets. Decoding drops a rule it cannot use instead of the whole list and
/// reports how many were dropped, so the owner can say so and the next write stores the cleaned list.
/// </remarks>
public static class PartitionRuleCodec
{
    private const string WithoutIcons = "v1";
    private const string WithIcons = "v2";
    private const string Absent = "-";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Encodes the rules of a configuration; the mode and revision are stored separately.</summary>
    public static string Encode(IEnumerable<PartitionRule> rules) => Encode(rules, allowIcons: false);

    internal static string EncodeBus(IEnumerable<PartitionRule> rules) => Encode(rules, allowIcons: true);

    private static string Encode(IEnumerable<PartitionRule> rules, bool allowIcons)
    {
        if (rules == null) throw new ArgumentNullException(nameof(rules));
        var entries = rules.ToArray();
        var withIcons = entries.Any(rule => rule.Icon != null);
        if (withIcons && !allowIcons) throw new ArgumentException("Only bus rules can save slot pictures.", nameof(rules));
        var builder = new StringBuilder(withIcons ? WithIcons : WithoutIcons);
        foreach (var rule in entries)
        {
            builder.Append('\n')
                .Append(Text(rule.RuleId)).Append('\t')
                .Append(rule.Slot.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(rule.Name == null ? Absent : Text(rule.Name)).Append('\t')
                .Append(rule.DisplayKey == null ? Absent : Key(rule.DisplayKey)).Append('\t')
                .Append(string.Join(",", rule.Conditions.Select(Condition)));
            if (withIcons) builder.Append('\t').Append(rule.Icon?.Field ?? Absent);
        }

        return builder.ToString();
    }

    /// <summary>Encodes one bus rule as a single row, always with its picture field.</summary>
    internal static string EncodeBusRule(PartitionRule rule) => EncodeBus(new[] { rule }).Split('\n')[1] +
        (rule.Icon == null ? "\t" + Absent : string.Empty);

    /// <summary>Decodes a row of <see cref="EncodeBusRule"/>; null when it cannot be read or used.</summary>
    internal static PartitionRule? DecodeBusRule(string row) =>
        DecodeLine(row, withIcons: true) is { } rule && rule.Validate() == null ? rule : null;

    /// <summary>
    /// Decodes the rules that can be used and counts the rest. A line that cannot be read, a rule that is invalid, or
    /// one that repeats an earlier rule's identifier or slot is dropped and the others stay; text of an unknown format
    /// version yields no rules and counts each of its lines.
    /// </summary>
    public static IReadOnlyList<PartitionRule> DecodeReadable(string text, out int dropped) =>
        DecodeReadable(text, allowIcons: false, out dropped, null);

    /// <summary>Decodes the usable rules of a bus list, which may carry slot pictures, and collects the other rows.</summary>
    internal static IReadOnlyList<PartitionRule> DecodeReadableBus(string text, ICollection<string> droppedRows) =>
        DecodeReadable(text, allowIcons: true, out _, droppedRows);

    private static IReadOnlyList<PartitionRule> DecodeReadable(string text, bool allowIcons, out int dropped,
        ICollection<string>? droppedRows)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        var lines = text.Split('\n');
        var withIcons = allowIcons && lines[0] == WithIcons;
        if (!withIcons && lines[0] != WithoutIcons)
        {
            dropped = Math.Max(1, lines.Length - 1);
            foreach (var line in lines.Length == 1 ? lines : lines.Skip(1)) droppedRows?.Add(line);
            return Array.Empty<PartitionRule>();
        }

        dropped = 0;
        var result = new List<PartitionRule>(lines.Length - 1);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var slots = new HashSet<int>();
        for (var index = 1; index < lines.Length; index++)
        {
            var rule = DecodeLine(lines[index], withIcons);
            if (rule == null || rule.Validate() != null || !ids.Add(rule.RuleId) || !slots.Add(rule.Slot))
            {
                dropped++;
                droppedRows?.Add(lines[index]);
            }
            else result.Add(rule);
        }

        return result.AsReadOnly();
    }

    private static PartitionRule? DecodeLine(string line, bool withIcons)
    {
        try
        {
            var fields = line.Split('\t');
            if (fields.Length != (withIcons ? 6 : 5)) return null;
            BusSlotAppearance? icon = null;
            if (withIcons && fields[5] != Absent)
            {
                var field = fields[5];
                if (field.Length > PartitionRule.MaximumIconFieldLength) return null;
                icon = BusSlotAppearance.Decode(field, allowBaseOnly: true);
                if (icon == null) return null;
            }
            var slot = int.Parse(fields[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            var name = fields[2] == Absent ? null : DecodeText(fields[2]);
            var display = fields[3] == Absent ? null : DecodeKey(fields[3]);
            var conditions = fields[4].Length == 0
                ? Array.Empty<PartitionCondition>()
                : fields[4].Split(',').Select(DecodeCondition).ToArray();
            return new PartitionRule(DecodeText(fields[0]), slot, name, display, conditions, icon);
        }
        catch (Exception error) when (error is FormatException or ArgumentException or OverflowException or DecoderFallbackException)
        {
            return null;
        }
    }

    private static string Condition(PartitionCondition condition) =>
        $"{Text(condition.FieldId)}|{((int)condition.Operator).ToString(CultureInfo.InvariantCulture)}|{Value(condition.Target)}|{Value(condition.Upper)}";

    private static PartitionCondition DecodeCondition(string token)
    {
        var parts = token.Split('|');
        if (parts.Length != 4) throw new FormatException("A condition has four parts.");
        var op = int.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture);
        return new PartitionCondition(DecodeText(parts[0]), (PartitionOperator)op, DecodeValue(parts[2]), DecodeValue(parts[3]));
    }

    private static string Value(PartitionValue? value) => value == null ? string.Empty
        : value.Kind == PartitionValueKind.Text ? "t" + Text(value.Text!)
        : value.Kind == PartitionValueKind.TextSet ? "s" + string.Join(".", value.Texts.Select(Text))
        : "n" + value.Number.ToString(CultureInfo.InvariantCulture);

    private static PartitionValue? DecodeValue(string token) => token.Length == 0 ? null
        : token[0] == 't' ? PartitionValue.Of(DecodeText(token.Substring(1)))
        : token[0] == 's' ? DecodeSet(token.Substring(1))
        : token[0] == 'n' ? PartitionValue.Of(long.Parse(token.Substring(1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture))
        : throw new FormatException("Unknown value kind.");

    // Only the form the encoder writes is read: two or more distinct texts in ordinal order.
    private static PartitionValue DecodeSet(string token)
    {
        var texts = token.Split('.').Select(DecodeText).ToArray();
        var value = PartitionValue.OfAny(texts);
        if (value.Kind != PartitionValueKind.TextSet || !value.Texts.SequenceEqual(texts, StringComparer.Ordinal))
            throw new FormatException("A set holds two or more distinct texts in order.");
        return value;
    }

    private static string Key(ItemKey key) => key.IsCanonical
        ? "c" + Text(key.Identifier) + "." + Convert.ToBase64String(key.CopyCanonicalState())
        : "l" + Text(key.Identifier);

    private static ItemKey DecodeKey(string token)
    {
        if (token.Length < 2) throw new FormatException("A display key is empty.");
        if (token[0] == 'l') return new ItemKey(DecodeText(token.Substring(1)));
        if (token[0] != 'c') throw new FormatException("Unknown display key kind.");
        var dot = token.IndexOf('.');
        if (dot < 0) throw new FormatException("A canonical display key has two parts.");
        return ItemKey.FromCanonical(DecodeText(token.Substring(1, dot - 1)), Convert.FromBase64String(token.Substring(dot + 1)));
    }

    private static string Text(string value) => Convert.ToBase64String(Utf8.GetBytes(value));

    private static string DecodeText(string token) => Utf8.GetString(Convert.FromBase64String(token));
}
