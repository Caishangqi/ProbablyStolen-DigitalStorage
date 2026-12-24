using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Machines.Bus;

/// <summary>What submitting a limit's text did.</summary>
public enum QuantitySubmit
{
    /// <summary>The text gave the limit it already had.</summary>
    Unchanged,

    /// <summary>The limit took the text's value.</summary>
    Changed,

    /// <summary>The text is not a number in range, or the limit is no longer listed; the limit keeps its value.</summary>
    Rejected,
}

/// <summary>
/// The quantity limits of one rule while its page is open. Adding a limit lists it without a number; blank text returns
/// it to waiting for a number, and text that is not a number in range keeps the last valid value.
/// </summary>
public sealed class QuantityRuleEditor
{
    private static readonly QuantityKind[] Order =
    {
        QuantityKind.SourceFloor, QuantityKind.TargetCeiling, QuantityKind.RestockThreshold, QuantityKind.TransferChunk,
    };

    /// <summary>Opens the limits of one rule.</summary>
    public QuantityRuleEditor(AdvancedLogisticsNode node) => Node = node ?? throw new ArgumentNullException(nameof(node));

    /// <summary>Gets the limits as edited.</summary>
    public AdvancedLogisticsNode Node { get; private set; }

    /// <summary>Gets the listed limits in display order.</summary>
    public IReadOnlyList<QuantityKind> Rows => Order.Where(kind => Node.Get(kind).IsSet).ToArray();

    /// <summary>Gets the limits that can still be added, in display order.</summary>
    public IReadOnlyList<QuantityKind> Addable => Order.Where(kind => Node.Supports(kind) && !Node.Get(kind).IsSet).ToArray();

    /// <summary>Gets the first reason the limits cannot run.</summary>
    public QuantityIssue Issue => QuantityValidator.Validate(Node);

    /// <summary>Takes limits read back from the bus, as after a refused write.</summary>
    public void Reset(AdvancedLogisticsNode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        if (!string.Equals(node.RuleId, Node.RuleId, StringComparison.Ordinal))
            throw new ArgumentException("The limits belong to another rule.", nameof(node));
        Node = node;
    }

    /// <summary>Lists a limit without a number; false when it is already listed.</summary>
    public bool Add(QuantityKind kind)
    {
        if (!Node.Supports(kind) || Node.Get(kind).IsSet) return false;
        Node = Node.With(kind, QuantityLimit.Pending);
        return true;
    }

    /// <summary>Removes a listed limit; false when it is not listed.</summary>
    public bool Remove(QuantityKind kind)
    {
        if (!Node.Get(kind).IsSet) return false;
        Node = Node.With(kind, QuantityLimit.Unset);
        return true;
    }

    /// <summary>Applies the text of a listed limit's field.</summary>
    public QuantitySubmit Submit(QuantityKind kind, string? text)
    {
        var current = Node.Get(kind);
        if (!current.IsSet) return QuantitySubmit.Rejected;
        QuantityLimit next;
        if (string.IsNullOrWhiteSpace(text)) next = QuantityLimit.Pending;
        else if (Node.UnitOf(kind) is { } unit ? !FluidVolumeText.TryParse(text, unit, out next) : !QuantityLimit.TryParse(text, out next)) return QuantitySubmit.Rejected;
        if (next == current) return QuantitySubmit.Unchanged;
        Node = Node.With(kind, next);
        return QuantitySubmit.Changed;
    }

    /// <summary>
    /// Changes the unit of a listed volume limit and keeps its number, so 5 mL becomes 5 L. Refused, with number and unit
    /// as they were, when the number is no valid volume in the new unit.
    /// </summary>
    public QuantitySubmit SetUnit(QuantityKind kind, FluidVolumeUnit unit)
    {
        var next = Node.Get(kind);
        if (!next.IsSet || Node.UnitOf(kind) is not { } current) return QuantitySubmit.Rejected;
        if (current == unit) return QuantitySubmit.Unchanged;
        if (!next.IsPending && !FluidVolumeText.TryParse(TextOf(kind), unit, out next)) return QuantitySubmit.Rejected;
        Node = Node.With(kind, next).With(kind, unit);
        return QuantitySubmit.Changed;
    }

    /// <summary>Gets the text key of the message for refused text.</summary>
    public string InvalidKey => Node.IsFluid ? "bus_quantity_volume_invalid" : "bus_quantity_invalid";

    /// <summary>Gets the field text of a limit: its number, in its unit for a volume, or blank while it waits for one.</summary>
    public string TextOf(QuantityKind kind) => Node.Get(kind).Value is not { } value ? string.Empty
        : Node.UnitOf(kind) is { } unit ? FluidVolumeText.Format(value, unit) : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets whether a listed limit is one the issue concerns.</summary>
    public bool IsMarked(QuantityKind kind) => QuantityValidator.Concerns(Issue, kind, Node);

    /// <summary>
    /// Gets whether the limits of a slot's rules apply. A blacklist slot moves only what matches none of its rules, so
    /// their limits never reach anything it moves.
    /// </summary>
    public static bool AppliesTo(BusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        return slot.Mode == PartitionMode.Whitelist;
    }

    /// <summary>Gets the number of listed limits of a rule, or null for none, for the badge on the rule's icon.</summary>
    public static string? BadgeOf(AdvancedLogisticsNode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        var count = Order.Count(kind => node.Get(kind).IsSet);
        return count == 0 ? null : count.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Gets the text key of a limit's name.</summary>
    public static string NameKey(QuantityKind kind) => "bus_quantity_" + Slug(kind);

    /// <summary>Gets the text key of what a limit does on a bus of the given kind.</summary>
    public static string DescriptionKey(QuantityKind kind, IOBusKind bus, bool fluid = false) =>
        NameKey(kind) + (fluid ? "_fluid" : string.Empty) + (bus == IOBusKind.Import ? "_import_desc" : "_export_desc");

    /// <summary>Gets the text key of an issue's message, or null when there is none.</summary>
    public static string? IssueKey(QuantityIssue issue) => issue switch
    {
        QuantityIssue.Pending => "bus_quantity_issue_pending",
        QuantityIssue.RestockAboveCeiling => "bus_quantity_issue_restock_above_ceiling",
        _ => null,
    };

    private static string Slug(QuantityKind kind) => kind switch
    {
        QuantityKind.SourceFloor => "source_floor",
        QuantityKind.TargetCeiling => "target_ceiling",
        QuantityKind.RestockThreshold => "restock_threshold",
        QuantityKind.TransferChunk => "transfer_chunk",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
