using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Common.Domain.Records;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Reads the slot lines of the whole-text formats used before <see cref="BusConfigCodec"/>. The oldest export lines carry
/// a Keep value, which is checked and discarded.
/// </summary>
internal static class BusSlotLineCodec
{
    private const string Absent = "-";
    private const int FieldCount = 9;
    private const int LegacyKeepField = 4;
    private const int LegacyMaximumKeep = 20;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>
    /// Decodes the slot lines from <paramref name="first"/> on; any bad line or repeated ordinal fails the whole text.
    /// Rules that cannot be used stay with their slot as unread records.
    /// </summary>
    internal static BusConfigFailure DecodeSlots(string[] lines, int first, bool legacyKeep, out List<BusSlotConfig> slots)
    {
        slots = new List<BusSlotConfig>(Math.Max(0, lines.Length - first));
        var seen = new HashSet<int>();
        for (var index = first; index < lines.Length; index++)
        {
            var failure = Decode(lines[index], legacyKeep, out var slot);
            if (failure != BusConfigFailure.None) return failure;
            if (!seen.Add(slot!.Ordinal)) return BusConfigFailure.DuplicateOrdinal;
            slots.Add(slot);
        }

        return BusConfigFailure.None;
    }

    /// <summary>
    /// Decodes one slot line. A rule that cannot be read or used, or an item rule outside the list, is kept as an unread
    /// record; the global rules that remain are numbered again in list order.
    /// </summary>
    private static BusConfigFailure Decode(string line, bool legacyKeep, out BusSlotConfig? slot)
    {
        slot = null;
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
            var itemRows = new List<string>();
            var decodedItems = PartitionRuleCodec.DecodeReadableBus(DecodeText(fields[7]), itemRows);
            var itemRules = decodedItems.Where(rule => rule.Slot < BusSlotConfig.ItemRuleCapacity).ToArray();
            itemRows.AddRange(decodedItems.Where(rule => rule.Slot >= BusSlotConfig.ItemRuleCapacity)
                .Select(PartitionRuleCodec.EncodeBusRule));
            var globalRows = new List<string>();
            var globalRules = PartitionRuleCodec.DecodeReadableBus(DecodeText(fields[8]), globalRows)
                .Select((rule, at) => rule.Slot == at ? rule : rule.With(slot: at)).ToArray();
            // Version 0 marks a row carried over from the old text; no codec reads it.
            var owner = BusRecordKinds.SlotOwner(ordinal);
            var unread = itemRows.Select(row => LeafRecord.Of(owner, BusRecordKinds.ItemRule, 0, row))
                .Concat(globalRows.Select(row => LeafRecord.Of(owner, BusRecordKinds.GlobalRule, 0, row)));

            slot = new BusSlotConfig(ordinal, target, path, mode, color, appearance, name, itemRules, globalRules,
                field != Absent && appearance == null ? field : null, BusSlotContent.Items, Array.Empty<BusFluidRule>(),
                unread, rulesLost: false, enabled: true);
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

    private static string DecodeText(string token) => Utf8.GetString(Convert.FromBase64String(token));
}
