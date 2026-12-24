using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Records;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Text form of a fluid cell's rule slots: a header, one record with the next slot id, and for each slot one record with
/// its grid cell and one with its rule. The slot id is outside the rule, so a rule that cannot be read only stops that
/// slot from taking liquid and stays saved as it was. Text of the earlier whole-partition forms, <c>v2;next=</c> and
/// <c>next=</c>, still reads; any damage in them refuses the text, and the oldest form keeps each slot's place, names and
/// color but none of its conditions.
/// </summary>
public static class FluidPartitionCodec
{
    /// <summary>The longest text accepted.</summary>
    public const int MaxTextLength = 256 * 1024;

    /// <summary>The maximum rules supported by any fluid cell bay.</summary>
    public const int MaxSlotLines = 1893;

    private const string RecordHeader = "fluid_partition";
    private const string CellOwner = "cell";
    private const string SlotOwner = "slot:";
    private const string NextKind = "next";
    private const string PlaceKind = "place";
    private const string RuleKind = "rule";
    private const int RecordVersion = 1;
    private const string Header = "v2;next=";
    private const string UnversionedHeader = "next=";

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
        var lines = new List<string> { LeafRecord.Of(CellOwner, NextKind, RecordVersion, Number(config.NextSlotId)).Line };
        for (var index = 0; index < config.Slots.Count; index++)
        {
            var slot = config.Slots[index];
            var owner = SlotOwner + Number(slot.SlotId);
            lines.Add(LeafRecord.Of(owner, PlaceKind, RecordVersion, Number(config.Positions[index])).Line);
            if (slot.DamagedLines is { } damaged) lines.AddRange(damaged);
            else lines.Add(LeafRecord.Of(owner, RuleKind, RecordVersion, FormatRule(slot)).Line);
        }

        var joined = LeafRecord.Join(RecordHeader, lines.Concat(config.LostLines));
        if (joined.Length > MaxTextLength) return false;
        text = joined;
        return true;
    }

    private static string FormatRule(FluidRuleSlot slot) => string.Join("\t",
        FluidConditionCodec.Format(slot.Conditions), Escape(slot.PartitionName),
        slot.TerminalName == null ? string.Empty : Escape(slot.TerminalName), slot.AutoNameEnabled ? "1" : "0",
        Number(slot.AutoNameMax),
        slot.ColorMode == FluidColorMode.Custom ? slot.CustomRgb!.Value.ToString("x6", CultureInfo.InvariantCulture) : "auto");

    /// <summary>
    /// Parses a configuration for a cell with <paramref name="capacity"/> slots. Returns false for text without any
    /// record, for slots the cell has no room for, and for any damage in an earlier form.
    /// </summary>
    public static bool TryParse(string? text, int capacity, out FluidPartitionConfig? config)
    {
        config = null;
        if (string.IsNullOrEmpty(text) || text!.Length > MaxTextLength || capacity < 1) return false;
        if (!text.StartsWith(Header, StringComparison.Ordinal) && !text.StartsWith(UnversionedHeader, StringComparison.Ordinal))
            return TryParseRecords(text, capacity, out config);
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

    private static bool TryParseRecords(string text, int capacity, out FluidPartitionConfig? config)
    {
        config = null;
        var records = LeafRecord.Split(RecordHeader, text);
        var bySlot = new SortedDictionary<int, List<LeafRecord>>();
        var lost = new List<string>();
        var nextIds = new List<int>();
        var known = false;
        foreach (var record in records)
        {
            if (record.Owner == CellOwner && record.Kind == NextKind)
            {
                known = true;
                // A damaged next id is rebuilt from the slots; there is nothing in it to keep.
                if (record.Version == RecordVersion && TryNumber(record.Payload, out var next)) nextIds.Add(next);
            }
            else if (record.Owner?.StartsWith(SlotOwner, StringComparison.Ordinal) == true && record.Kind is PlaceKind or RuleKind &&
                TryNumber(record.Owner.Substring(SlotOwner.Length), out var id) && id < int.MaxValue)
            {
                known = true;
                if (!bySlot.TryGetValue(id, out var list)) bySlot.Add(id, list = new List<LeafRecord>());
                list.Add(record);
            }
            else lost.Add(record.Line);
        }

        if (!known || bySlot.Count > Math.Min(capacity, MaxSlotLines)) return false;
        var placed = new List<(int Position, FluidRuleSlot Slot)>();
        var unplaced = new List<FluidRuleSlot>();
        var taken = new HashSet<int>();
        foreach (var (id, list) in bySlot)
        {
            var rules = list.Where(record => record.Kind == RuleKind).ToArray();
            var slot = rules.Length == 1 && rules[0].Version == RecordVersion &&
                TryParseRule(id, rules[0].Payload.Split('\t'), false, out var read)
                ? read! : FluidRuleSlot.Damaged(id, rules.Select(record => record.Line));
            var places = list.Where(record => record.Kind == PlaceKind).ToArray();
            if (places.Length == 1 && places[0].Version == RecordVersion && TryNumber(places[0].Payload, out var position))
            {
                if (position >= capacity || position >= MaxSlotLines) return false;
                if (taken.Add(position))
                {
                    placed.Add((position, slot));
                    continue;
                }
            }

            unplaced.Add(slot);
        }

        var cell = 0;
        foreach (var slot in unplaced)
        {
            while (!taken.Add(cell)) cell++;
            placed.Add((cell, slot));
        }

        var nextId = Math.Max(nextIds.Count == 0 ? 0 : nextIds.Max(), bySlot.Count == 0 ? 0 : bySlot.Keys.Max() + 1);
        config = FluidPartitionConfig.Of(capacity, placed, nextId).WithLostLines(lost);
        return true;
    }

    private static bool TryParseSlot(string line, bool unversioned, out int position, out FluidRuleSlot? slot)
    {
        slot = null;
        position = -1;
        var fields = line.Split('\t');
        if (fields.Length != (unversioned ? 9 : 8) || !TryNumber(fields[0], out var id) || !TryNumber(fields[1], out position))
            return false;
        if (!unversioned) return TryParseRule(id, fields.Skip(2).ToArray(), false, out slot);
        return IsUnversionedRule(fields[2], fields[3]) &&
            TryParseRule(id, new[] { string.Empty }.Concat(fields.Skip(4)).ToArray(), true, out slot);
    }

    // Conditions, partition name, terminal name, automatic naming, automatic name size, color.
    private static bool TryParseRule(int id, string[] fields, bool unversioned, out FluidRuleSlot? slot)
    {
        slot = null;
        if (fields.Length != 6 || !FluidConditionCodec.TryParse(fields[0], out var conditions)) return false;
        if (!TryUnescape(fields[1], out var partitionName) || !TryUnescape(fields[2], out var terminalName)) return false;
        if (fields[3] != "0" && fields[3] != "1") return false;
        if (!TryNumber(fields[4], out var autoMax)) return false;
        if (unversioned) autoMax = Math.Min(autoMax, FluidRuleSlot.MaxAutoNameMax);
        var mode = FluidColorMode.Auto;
        int? rgb = null;
        if (fields[5] != "auto")
        {
            if (fields[5].Length != 6 || !int.TryParse(fields[5], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ||
                value.ToString("x6", CultureInfo.InvariantCulture) != fields[5]) return false;
            mode = FluidColorMode.Custom;
            rgb = value;
        }

        try
        {
            slot = new FluidRuleSlot(id, conditions, partitionName!, terminalName!.Length == 0 ? null : terminalName,
                fields[3] == "1", autoMax, mode, rgb);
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

    private static string Number(int value) => FluidConditionCodec.Number(value);

    private static bool TryNumber(string text, out int value) => FluidConditionCodec.TryNumber(text, out value);

    private static string Escape(string text) => FluidConditionCodec.Escape(text);

    private static bool TryUnescape(string text, out string? value) => FluidConditionCodec.TryUnescape(text, out value);
}
