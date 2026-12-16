using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Text form of a fluid cell's rule slots. The first line is <c>v2;next=&lt;id&gt;</c>; each further line is one slot,
/// tab-separated: id, grid cell, conditions, partition name, terminal name, automatic naming, automatic name size, color.
/// A condition is <c>liquid:operator[:threshold[:upper]]</c>. Names and liquid ids are percent-encoded. Text from before
/// the version line keeps each slot's place, names and color but none of its conditions, so such a slot takes any
/// liquid. Any other invalid text is refused whole: a damaged partition never reads as an empty one.
/// </summary>
public static class FluidPartitionCodec
{
    /// <summary>The longest text accepted.</summary>
    public const int MaxTextLength = 64 * 1024;

    /// <summary>The maximum rules supported by any fluid cell bay.</summary>
    public const int MaxSlotLines = 1893;

    private const string Header = "v2;next=";
    private const string UnversionedHeader = "next=";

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

    /// <summary>Formats a configuration.</summary>
    public static string Format(FluidPartitionConfig config)
    {
        if (!TryFormat(config, out var text)) throw new ArgumentException("Fluid partition exceeds the codec bounds.", nameof(config));
        return text!;
    }

    /// <summary>Formats a partition only if its text fits the codec bounds.</summary>
    public static bool TryFormat(FluidPartitionConfig config, out string? text)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        text = null;
        if (config.Slots.Count > MaxSlotLines || config.Positions.Any(position => position >= MaxSlotLines)) return false;
        var builder = new StringBuilder(Header).Append(Number(config.NextSlotId));
        for (var index = 0; index < config.Slots.Count; index++)
        {
            var slot = config.Slots[index];
            builder.Append('\n').Append(Number(slot.SlotId)).Append('\t')
                .Append(Number(config.Positions[index])).Append('\t')
                .Append(string.Join(",", slot.Conditions.Select(FormatCondition))).Append('\t')
                .Append(Escape(slot.PartitionName)).Append('\t')
                .Append(slot.TerminalName == null ? string.Empty : Escape(slot.TerminalName)).Append('\t')
                .Append(slot.AutoNameEnabled ? '1' : '0').Append('\t')
                .Append(Number(slot.AutoNameMax)).Append('\t')
                .Append(slot.ColorMode == FluidColorMode.Custom ? slot.CustomRgb!.Value.ToString("x6", CultureInfo.InvariantCulture) : "auto");
            if (builder.Length > MaxTextLength) return false;
        }

        text = builder.ToString();
        return true;
    }

    /// <summary>Strictly parses a configuration for a cell with <paramref name="capacity"/> slots.</summary>
    public static bool TryParse(string? text, int capacity, out FluidPartitionConfig? config)
    {
        config = null;
        if (string.IsNullOrEmpty(text) || text!.Length > MaxTextLength || capacity < 1) return false;
        var lines = text.Split('\n');
        if (lines.Length - 1 > Math.Min(capacity, MaxSlotLines)) return false;
        bool unversioned;
        string next;
        if (lines[0].StartsWith(Header, StringComparison.Ordinal))
        {
            unversioned = false;
            next = lines[0].Substring(Header.Length);
        }
        else if (lines[0].StartsWith(UnversionedHeader, StringComparison.Ordinal))
        {
            unversioned = true;
            next = lines[0].Substring(UnversionedHeader.Length);
        }
        else return false;

        if (!TryNumber(next, out var nextId)) return false;
        var slots = new List<(int Position, FluidRuleSlot Slot)>();
        for (var index = 1; index < lines.Length; index++)
        {
            if (!TryParseSlot(lines[index], unversioned, out var position, out var slot) || position >= MaxSlotLines) return false;
            slots.Add((position, slot!));
        }

        try
        {
            config = FluidPartitionConfig.Of(capacity, slots, nextId);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool TryParseSlot(string line, bool unversioned, out int position, out FluidRuleSlot? slot)
    {
        slot = null;
        position = -1;
        var fields = line.Split('\t');
        if (fields.Length != (unversioned ? 9 : 8) || !TryNumber(fields[0], out var id) || !TryNumber(fields[1], out position))
            return false;
        var conditions = new List<FluidCondition>();
        if (unversioned)
        {
            if (!IsUnversionedRule(fields[2], fields[3])) return false;
            fields = new[] { fields[0], fields[1], string.Empty }.Concat(fields.Skip(4)).ToArray();
        }
        else if (fields[2].Length > 0)
        {
            foreach (var part in fields[2].Split(','))
            {
                if (!TryParseCondition(part, out var condition)) return false;
                conditions.Add(condition!);
            }
        }

        if (!TryUnescape(fields[3], out var partitionName) || !TryUnescape(fields[4], out var terminalName)) return false;
        if (fields[5] != "0" && fields[5] != "1") return false;
        if (!TryNumber(fields[6], out var autoMax)) return false;
        if (unversioned) autoMax = Math.Min(autoMax, FluidRuleSlot.MaxAutoNameMax);
        var mode = FluidColorMode.Auto;
        int? rgb = null;
        if (fields[7] != "auto")
        {
            if (fields[7].Length != 6 || !int.TryParse(fields[7], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ||
                value.ToString("x6", CultureInfo.InvariantCulture) != fields[7]) return false;
            mode = FluidColorMode.Custom;
            rgb = value;
        }

        try
        {
            slot = new FluidRuleSlot(id, conditions, partitionName!, terminalName!.Length == 0 ? null : terminalName,
                fields[5] == "1", autoMax, mode, rgb);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // Text from before the version line listed liquids and conditions in a form whose meaning is gone; it is still
    // checked so damage is caught, then dropped.
    private static bool IsUnversionedRule(string recipe, string conditions)
    {
        if (recipe.Length == 0) return false;
        var liquids = recipe.Split(',');
        if (liquids.Any(part => !TryUnescape(part, out var liquid) || string.IsNullOrWhiteSpace(liquid)) ||
            liquids.Distinct(StringComparer.Ordinal).Count() != liquids.Length) return false;
        return conditions.Length == 0 || conditions.Split(',').All(part =>
        {
            var pieces = part.Split(':');
            return pieces.Length == 3 && TryUnescape(pieces[0], out var liquid) && !string.IsNullOrWhiteSpace(liquid) &&
                pieces[1] is "c" or "a" or "b" && TryNumber(pieces[2], out _);
        });
    }

    private static string FormatCondition(FluidCondition condition)
    {
        var text = Escape(condition.Key.LiquidId) + ":" + Tokens[condition.Operator];
        if (condition.HasThreshold) text += ":" + Number(condition.PartsPerMillion);
        if (condition.Operator == PartitionOperator.Range) text += ":" + Number(condition.UpperPartsPerMillion);
        return text;
    }

    private static bool TryParseCondition(string text, out FluidCondition? condition)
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

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
        value.ToString(CultureInfo.InvariantCulture) == text;

    private static string Escape(string text) => Uri.EscapeDataString(text);

    private static bool TryUnescape(string text, out string? value)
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
}
