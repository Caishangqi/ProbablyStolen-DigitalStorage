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

    /// <summary>The text is not a whole number in range, or the limit is no longer listed; the limit keeps its value.</summary>
    Rejected,
}

/// <summary>
/// The quantity limits of one item rule while its page is open. Adding a limit lists it without a number; blank text
/// returns it to waiting for a number, and text that is not a whole number in range keeps the last valid value.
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
    public IReadOnlyList<QuantityKind> Addable => Order.Where(kind => !Node.Get(kind).IsSet).ToArray();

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
        if (Node.Get(kind).IsSet) return false;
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
        else if (!QuantityLimit.TryParse(text, out next)) return QuantitySubmit.Rejected;
        if (next == current) return QuantitySubmit.Unchanged;
        Node = Node.With(kind, next);
        return QuantitySubmit.Changed;
    }

    /// <summary>Gets whether a listed limit is one the issue concerns.</summary>
    public bool IsMarked(QuantityKind kind) => QuantityValidator.Concerns(Issue, kind, Node);

    /// <summary>
    /// Gets whether the limits of a slot's item rules apply. A blacklist slot moves only items that match none of its item
    /// rules, so their limits never reach a moved item.
    /// </summary>
    public static bool AppliesTo(BusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        return slot.Mode == PartitionMode.Whitelist;
    }

    /// <summary>Gets the field text of a limit: its number, or blank while it waits for one.</summary>
    public static string TextOf(QuantityLimit limit) => limit.Value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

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
    public static string DescriptionKey(QuantityKind kind, IOBusKind bus) =>
        NameKey(kind) + (bus == IOBusKind.Import ? "_import_desc" : "_export_desc");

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
