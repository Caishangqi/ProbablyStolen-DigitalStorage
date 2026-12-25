using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Records;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>The record kinds of a saved bus configuration.</summary>
internal static class BusRecordKinds
{
    internal const string BusOwner = "bus";
    internal const string Scheduling = "scheduling";
    internal const string Content = "type";
    internal const string Link = "link";
    internal const string View = "view";
    internal const string Mode = "mode";
    internal const string Switch = "switch";
    internal const string ItemRule = "item.rule";
    internal const string GlobalRule = "global.rule";
    internal const string FluidRule = "fluid.rule";
    private const string SlotPrefix = "slot:";

    internal static string SlotOwner(int ordinal) => SlotPrefix + ordinal.ToString(CultureInfo.InvariantCulture);

    internal static bool TrySlot(string? owner, out int ordinal)
    {
        ordinal = -1;
        return owner?.StartsWith(SlotPrefix, StringComparison.Ordinal) == true &&
            LeafRecord.TryNumber(owner.Substring(SlotPrefix.Length), out ordinal);
    }
}

/// <summary>
/// Saves a bus configuration as independent records: the scheduling mode, and for each slot its type, link, look, list
/// mode, switch and every rule. Each record names its slot and carries its own version, so changing or damaging one never
/// touches the others. Reading always succeeds: a record that cannot be read is kept as it is, written back, and its
/// slot runs, falls back or pauses as <see cref="BusSlotConfig.Fault"/> says.
/// </summary>
public static class BusConfigCodec
{
    private const string Header = "bus_config";
    private const int Version = 1;
    private const string SwitchedOff = "off";

    /// <summary>Encodes a configuration of one kind of bus.</summary>
    /// <exception cref="ArgumentException">The configuration uses a mode this kind of bus does not have.</exception>
    public static string Encode(BusConfig config, IOBusKind kind)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (kind == IOBusKind.Import && config.Scheduling == BusSchedulingMode.Random)
            throw new ArgumentException("Import bus scheduling must be sequential or round-robin.", nameof(config));
        if (kind == IOBusKind.Export && config.Slots.Any(slot => slot.Mode != PartitionMode.Whitelist))
            throw new ArgumentException("Export bus slots are whitelists.", nameof(config));
        var lines = new List<string>();
        void Add(string owner, string recordKind, string payload) => lines.Add(LeafRecord.Of(owner, recordKind, Version, payload).Line);

        if (config.Unread.All(record => record.Kind != BusRecordKinds.Scheduling))
            Add(BusRecordKinds.BusOwner, BusRecordKinds.Scheduling, SchedulingToken(config.Scheduling));
        foreach (var slot in config.Slots)
        {
            var owner = BusRecordKinds.SlotOwner(slot.Ordinal);
            var unread = new HashSet<string>(slot.Unread.Select(record => record.Kind), StringComparer.Ordinal);
            if (!unread.Contains(BusRecordKinds.Content))
                Add(owner, BusRecordKinds.Content, slot.Content == BusSlotContent.Fluids ? "liquid" : "item");
            if (!unread.Contains(BusRecordKinds.Link) && (slot.Target != null || slot.LastPath != null))
                Add(owner, BusRecordKinds.Link, (slot.Target?.ToText() ?? "-") + "\t" + LeafRecord.EncodeText(slot.LastPath));
            if (!unread.Contains(BusRecordKinds.View))
                Add(owner, BusRecordKinds.View, string.Join("\t", slot.Color.ToHex(), LeafRecord.EncodeText(slot.Name),
                    slot.Appearance?.Field ?? slot.OpaqueAppearance ?? "-"));
            if (!unread.Contains(BusRecordKinds.Mode))
                Add(owner, BusRecordKinds.Mode, slot.Mode == PartitionMode.Whitelist ? "W" : "B");
            // Only a slot that is off has this record, so settings saved without it stay on.
            if (!unread.Contains(BusRecordKinds.Switch) && !slot.Enabled) Add(owner, BusRecordKinds.Switch, SwitchedOff);
            foreach (var rule in slot.ItemRules) Add(owner, BusRecordKinds.ItemRule, PartitionRuleCodec.EncodeBusRule(rule));
            foreach (var rule in slot.GlobalRules) Add(owner, BusRecordKinds.GlobalRule, PartitionRuleCodec.EncodeBusRule(rule));
            foreach (var rule in slot.FluidRules) Add(owner, BusRecordKinds.FluidRule, FluidRuleText(rule));
            lines.AddRange(slot.Unread.Select(record => record.Line));
        }

        return LeafRecord.Join(Header, lines.Concat(config.Unread.Select(record => record.Line)));
    }

    /// <summary>Decodes saved text; damaged parts stay in the configuration as unread records.</summary>
    public static BusConfig Decode(string text, IOBusKind kind)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        var bySlot = new SortedDictionary<int, List<LeafRecord>>();
        var scheduling = new List<LeafRecord>();
        var unowned = new List<LeafRecord>();
        foreach (var record in LeafRecord.Split(Header, text))
        {
            if (BusRecordKinds.TrySlot(record.Owner, out var ordinal))
            {
                if (!bySlot.TryGetValue(ordinal, out var records)) bySlot.Add(ordinal, records = new List<LeafRecord>());
                records.Add(record);
            }
            else if (record.Owner == BusRecordKinds.BusOwner && record.Kind == BusRecordKinds.Scheduling) scheduling.Add(record);
            else unowned.Add(record);
        }

        var unread = new List<LeafRecord>(unowned);
        var order = Single(scheduling, unread, (string payload, out BusSchedulingMode mode) => TryScheduling(payload, kind, out mode),
            BusSchedulingMode.Default);
        // A setting of the bus itself, from a later version, is no slot's rule; anything else might have been one.
        var rulesLost = unowned.Any(record => record.Owner != BusRecordKinds.BusOwner);
        return BusConfig.Of(bySlot.Select(entry => DecodeSlot(entry.Key, entry.Value, kind, rulesLost)), order).WithUnread(unread);
    }

    /// <summary>Gets whether two configurations encode to the same text.</summary>
    public static bool SameAs(BusConfig left, BusConfig right, IOBusKind kind) =>
        string.Equals(Encode(left, kind), Encode(right, kind), StringComparison.Ordinal);

    private delegate bool Reader<T>(string payload, out T value);

    private static BusSlotConfig DecodeSlot(int ordinal, IReadOnlyList<LeafRecord> records, IOBusKind kind, bool rulesLost)
    {
        var unread = records.Where(record => record.Kind is not (BusRecordKinds.Content or BusRecordKinds.Link or BusRecordKinds.View or
            BusRecordKinds.Mode or BusRecordKinds.Switch or BusRecordKinds.ItemRule or BusRecordKinds.GlobalRule or BusRecordKinds.FluidRule)).ToList();
        IReadOnlyList<LeafRecord> Of(string recordKind) => records.Where(record => record.Kind == recordKind).ToArray();

        // Every slot is written with a type and a list mode. Without one, what the slot moved is not known.
        IReadOnlyList<LeafRecord> Required(string recordKind) => Of(recordKind) is { Count: > 0 } found ? found
            : new[] { LeafRecord.Of(BusRecordKinds.SlotOwner(ordinal), recordKind, 0, string.Empty) };

        var content = Single(Required(BusRecordKinds.Content), unread, TryContent, BusSlotContent.Items);
        var link = Single(Of(BusRecordKinds.Link), unread, TryLink, (Target: (BusTargetKey?)null, Path: (string?)null));
        var view = Single(Of(BusRecordKinds.View), unread, TryView,
            (Color: BusSlotColor.Default, Name: (string?)null, Icon: "-"));
        var mode = Single(Required(BusRecordKinds.Mode), unread, (string payload, out PartitionMode value) => TryMode(payload, kind, out value),
            PartitionMode.Whitelist);
        var switches = Of(BusRecordKinds.Switch);
        var enabled = switches.Count == 0 || Single(switches, unread, TrySwitch, fallback: true);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var cells = new HashSet<int>();
        var items = Many(Of(BusRecordKinds.ItemRule), unread, PartitionRuleCodec.DecodeBusRule, rule =>
            rule.Slot is >= 0 and < BusSlotConfig.ItemRuleCapacity && !cells.Contains(rule.Slot) && ids.Add(rule.RuleId) && cells.Add(rule.Slot));
        var globals = Many(Of(BusRecordKinds.GlobalRule), unread, PartitionRuleCodec.DecodeBusRule, rule => ids.Add(rule.RuleId))
            .OrderBy(rule => rule.Slot).Select((rule, at) => rule.Slot == at ? rule : rule.With(slot: at));
        cells.Clear();
        var fluids = Many(Of(BusRecordKinds.FluidRule), unread, DecodeFluidRule, rule =>
            !cells.Contains(rule.Slot) && ids.Add(rule.RuleId) && cells.Add(rule.Slot));

        var appearance = view.Icon == "-" ? null : BusSlotAppearance.Decode(view.Icon);
        return new BusSlotConfig(ordinal, link.Target, link.Path, mode, view.Color, appearance, view.Name, items, globals,
            view.Icon != "-" && appearance == null ? view.Icon : null, content, fluids, unread, rulesLost, enabled);
    }

    // A leaf saved twice is as unclear as one that cannot be read: every copy is kept and none is used. A link
    // or look that is missing altogether has its default.
    private static T Single<T>(IReadOnlyList<LeafRecord> records, List<LeafRecord> unread, Reader<T> read, T fallback)
    {
        if (records.Count == 1 && records[0].Version == Version && read(records[0].Payload, out var value)) return value;
        unread.AddRange(records);
        return fallback;
    }

    private static IReadOnlyList<T> Many<T>(IReadOnlyList<LeafRecord> records, List<LeafRecord> unread, Func<string, T?> read,
        Func<T, bool> accept) where T : class
    {
        var result = new List<T>(records.Count);
        foreach (var record in records)
        {
            if (record.Version != Version || read(record.Payload) is not { } value) unread.Add(record);
            else if (accept(value)) result.Add(value);
            // A rule whose cell or id is taken must not come back once the other rule moves; version 0 keeps it unread.
            else unread.Add(LeafRecord.Of(record.Owner!, record.Kind, 0, record.Payload));
        }

        return result;
    }

    private static bool TryContent(string payload, out BusSlotContent content)
    {
        content = payload == "liquid" ? BusSlotContent.Fluids : BusSlotContent.Items;
        return payload is "liquid" or "item";
    }

    private static bool TryLink(string payload, out (BusTargetKey? Target, string? Path) link)
    {
        link = default;
        var fields = payload.Split('\t');
        if (fields.Length != 2 || !LeafRecord.TryDecodeText(fields[1], out var path)) return false;
        if (fields[0] == "-") link = (null, path);
        else if (BusTargetKey.TryParse(fields[0], out var target)) link = (target, path);
        else return false;
        return true;
    }

    private static bool TryView(string payload, out (BusSlotColor Color, string? Name, string Icon) view)
    {
        view = default;
        var fields = payload.Split('\t');
        if (fields.Length != 3 || fields[2].Length == 0 || !BusSlotColor.TryParseHex(fields[0], out var color) ||
            !LeafRecord.TryDecodeText(fields[1], out var name)) return false;
        view = (color, name, fields[2]);
        return true;
    }

    private static bool TryMode(string payload, IOBusKind kind, out PartitionMode mode)
    {
        mode = payload == "B" ? PartitionMode.Blacklist : PartitionMode.Whitelist;
        return payload == "W" || payload == "B" && kind == IOBusKind.Import;
    }

    private static bool TrySwitch(string payload, out bool enabled)
    {
        enabled = false;
        return payload == SwitchedOff;
    }

    private static string SchedulingToken(BusSchedulingMode mode) => mode switch
    {
        BusSchedulingMode.Default => "D",
        BusSchedulingMode.RoundRobin => "R",
        BusSchedulingMode.Random => "X",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static bool TryScheduling(string payload, IOBusKind kind, out BusSchedulingMode mode)
    {
        mode = payload switch
        {
            "R" => BusSchedulingMode.RoundRobin,
            "X" => BusSchedulingMode.Random,
            _ => BusSchedulingMode.Default,
        };
        return payload is "D" or "R" || payload == "X" && kind == IOBusKind.Export;
    }

    private static string FluidRuleText(BusFluidRule rule) => string.Join("\t", LeafRecord.EncodeText(rule.RuleId),
        rule.Slot.ToString(CultureInfo.InvariantCulture), LeafRecord.EncodeText(rule.Name),
        rule.SampleRgb?.ToString("x6", CultureInfo.InvariantCulture) ?? "-", FluidConditionCodec.Format(rule.Conditions)) +
        (rule.Sample is { } sample ? "\t" + SampleText(sample) : string.Empty);

    private static string SampleText(FluidMixture sample) => string.Join(",", sample.Components.Select(part =>
        FluidConditionCodec.Escape(part.Key.LiquidId) + ":" + part.Value.ToString(CultureInfo.InvariantCulture)));

    private static bool TrySample(string text, out FluidMixture? sample)
    {
        sample = null;
        var parts = new Dictionary<FluidKey, long>();
        foreach (var part in text.Split(','))
        {
            var fields = part.Split(':');
            if (fields.Length != 2 || !FluidConditionCodec.TryUnescape(fields[0], out var liquid) || string.IsNullOrWhiteSpace(liquid) ||
                !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || amount == 0 ||
                !parts.TryAdd(FluidKey.Of(liquid!), amount)) return false;
        }

        try { sample = FluidMixture.Of(parts); }
        catch (OverflowException) { return false; }
        return true;
    }

    // The sample is the last field and only present when the rule has one.
    private static BusFluidRule? DecodeFluidRule(string payload)
    {
        var fields = payload.Split('\t');
        if (fields.Length is not (5 or 6) || !LeafRecord.TryDecodeText(fields[0], out var id) || string.IsNullOrEmpty(id) ||
            !LeafRecord.TryNumber(fields[1], out var slot) || !LeafRecord.TryDecodeText(fields[2], out var name) ||
            !FluidConditionCodec.TryParse(fields[4], out var conditions)) return null;
        FluidMixture? sample = null;
        if (fields.Length == 6 && !TrySample(fields[5], out sample)) return null;
        int? rgb = null;
        if (fields[3] != "-")
        {
            if (fields[3].Length != 6 || !int.TryParse(fields[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) return null;
            rgb = value;
        }

        try { return new BusFluidRule(id!, slot, conditions, name, rgb, sample); }
        catch (ArgumentException) { return null; }
    }
}
