using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Why saved bus configuration cannot be read.</summary>
public enum BusConfigFailure
{
    /// <summary>The configuration was read.</summary>
    None,
    /// <summary>The schema tag names a version this build does not know.</summary>
    UnknownSchema,
    /// <summary>Only one of the schema and data tags is present.</summary>
    MissingTag,
    /// <summary>The data text starts with an unknown format version.</summary>
    UnknownVersion,
    /// <summary>A line does not have the expected fields or a field cannot be decoded.</summary>
    MalformedLine,
    /// <summary>Two lines name the same slot.</summary>
    DuplicateOrdinal,
    /// <summary>A value is outside its allowed range.</summary>
    ValueOutOfRange,
}

/// <summary>Current slot lines omit Keep. Previous lines read and discard its value while preserving other settings.</summary>
internal static class BusSlotLineCodec
{
    private const string Absent = "-";
    private const int FieldCount = 9;
    private const int LegacyKeepField = 4;
    private const int LegacyMaximumKeep = 20;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Appends a newline and the slot line.</summary>
    internal static void Append(StringBuilder builder, BusSlotConfig slot)
    {
        builder.Append('\n')
            .Append(slot.Ordinal.ToString(CultureInfo.InvariantCulture)).Append('\t')
            .Append(slot.Target?.ToText() ?? Absent).Append('\t')
            .Append(Optional(slot.LastPath)).Append('\t')
            .Append(slot.Mode == PartitionMode.Whitelist ? 'W' : 'B').Append('\t')
            .Append(slot.Color.ToHex()).Append('\t')
            .Append(slot.Appearance?.Field ?? slot.OpaqueAppearance ?? Absent).Append('\t')
            .Append(Optional(slot.Name)).Append('\t')
            .Append(Text(PartitionRuleCodec.EncodeBus(slot.ItemRules))).Append('\t')
            .Append(Text(PartitionRuleCodec.EncodeBus(slot.GlobalRules)));
    }

    /// <summary>
    /// Decodes the slot lines from <paramref name="first"/> on; any bad line or repeated ordinal fails the whole text.
    /// Rules that cannot be used are dropped from their slot and counted in <paramref name="droppedRules"/>.
    /// </summary>
    internal static BusConfigFailure DecodeSlots(string[] lines, int first, bool legacyKeep, out List<BusSlotConfig> slots,
        out int droppedRules)
    {
        slots = new List<BusSlotConfig>(Math.Max(0, lines.Length - first));
        droppedRules = 0;
        var seen = new HashSet<int>();
        for (var index = first; index < lines.Length; index++)
        {
            var failure = Decode(lines[index], legacyKeep, out var slot, out var dropped);
            if (failure != BusConfigFailure.None) return failure;
            droppedRules += dropped;
            if (!seen.Add(slot!.Ordinal)) return BusConfigFailure.DuplicateOrdinal;
            slots.Add(slot);
        }

        return BusConfigFailure.None;
    }

    /// <summary>
    /// Decodes one slot line. A rule that cannot be read or used is dropped and counted; an item rule outside the list
    /// is dropped too, and the global rules that remain are numbered again in list order.
    /// </summary>
    internal static BusConfigFailure Decode(string line, bool legacyKeep, out BusSlotConfig? slot, out int droppedRules)
    {
        slot = null;
        droppedRules = 0;
        var fields = line.Split('\t');
        if (legacyKeep)
        {
            if (fields.Length != FieldCount + 1) return BusConfigFailure.MalformedLine;
            if (!TryStrictInt(fields[LegacyKeepField], out var keep)) return BusConfigFailure.MalformedLine;
            if (keep > LegacyMaximumKeep) return BusConfigFailure.ValueOutOfRange;
            fields = fields.Where((_, index) => index != LegacyKeepField).ToArray();
        }

        if (fields.Length != FieldCount) return BusConfigFailure.MalformedLine;
        try
        {
            if (!TryStrictInt(fields[0], out var ordinal)) return BusConfigFailure.MalformedLine;
            BusTargetKey? target = null;
            if (fields[1] != Absent)
            {
                if (!BusTargetKey.TryParse(fields[1], out var key))
                    return BusConfigFailure.MalformedLine;
                target = key;
            }

            var path = DecodeOptional(fields[2]);
            PartitionMode mode;
            switch (fields[3])
            {
                case "W":
                    mode = PartitionMode.Whitelist;
                    break;
                case "B":
                    mode = PartitionMode.Blacklist;
                    break;
                default:
                    return BusConfigFailure.MalformedLine;
            }

            if (!BusSlotColor.TryParseHex(fields[4], out var color)) return BusConfigFailure.MalformedLine;
            var name = DecodeOptional(fields[6]);
            var field = fields[5];
            var appearance = field != Absent ? BusSlotAppearance.Decode(field) : null;
            var decodedItems = PartitionRuleCodec.DecodeReadableBus(DecodeText(fields[7]), out var droppedItems);
            var itemRules = decodedItems.Where(rule => rule.Slot < BusSlotConfig.ItemRuleCapacity).ToArray();
            var globalRules = PartitionRuleCodec.DecodeReadableBus(DecodeText(fields[8]), out var droppedGlobals)
                .Select((rule, at) => rule.Slot == at ? rule : rule.With(slot: at)).ToArray();
            droppedRules = droppedItems + decodedItems.Count - itemRules.Length + droppedGlobals;

            slot = new BusSlotConfig(ordinal, target, path, mode, color, appearance, name, itemRules, globalRules,
                field != Absent && appearance == null ? field : null);
            return BusConfigFailure.None;
        }
        catch (Exception error) when (error is FormatException or DecoderFallbackException)
        {
            return BusConfigFailure.MalformedLine;
        }
        catch (ArgumentException)
        {
            return BusConfigFailure.ValueOutOfRange;
        }
    }

    private static string Optional(string? value) => value == null ? Absent : Text(value);

    private static string? DecodeOptional(string token) => token == Absent ? null : DecodeText(token);

    // Rejects signs and leading zeros so every accepted line re-encodes to the same text.
    private static bool TryStrictInt(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || (text.Length > 1 && text[0] == '0')) return false;
        foreach (var ch in text)
            if (ch < '0' || ch > '9') return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string Text(string value) => Convert.ToBase64String(Utf8.GetBytes(value));

    private static string DecodeText(string token) => Utf8.GetString(Convert.FromBase64String(token));
}
