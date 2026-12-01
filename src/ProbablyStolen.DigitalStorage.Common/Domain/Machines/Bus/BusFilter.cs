using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Decides which items one bus slot moves. Item rules and global rules combine with OR. An item whose result is
/// unknown stays where it is, because moving is the action that cannot be taken back by the bus.
/// </summary>
/// <remarks>
/// An import slot without rules moves everything and honours its list mode. An export slot only ever sends what its
/// list names: the mode field is ignored and an empty list sends nothing, so a slot never empties the network into
/// a target by accident.
/// </remarks>
public sealed class BusFilter
{
    private readonly IOBusKind _kind;
    private readonly PartitionMode _mode;
    private readonly RulePartitionList _rules;

    /// <summary>Creates the filter of one slot configuration.</summary>
    public BusFilter(IOBusKind kind, BusSlotConfig slot, IItemAttributeSource attributes)
    {
        if (!Enum.IsDefined(typeof(IOBusKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        _kind = kind;
        _mode = slot.Mode;
        ItemRules = slot.ItemRules;
        GlobalRules = slot.GlobalRules;
        _rules = new RulePartitionList(slot.ItemRules.Concat(slot.GlobalRules), attributes);
    }

    /// <summary>Gets whether the slot has no rules.</summary>
    public bool IsEmpty => _rules.IsEmpty();

    /// <summary>Gets whether the slot moves every item: an import slot without rules.</summary>
    public bool AdmitsEverything => _kind == IOBusKind.Import && IsEmpty;

    /// <summary>Gets the item rules ordered by list position.</summary>
    public IReadOnlyList<PartitionRule> ItemRules { get; }

    /// <summary>Gets the rules that apply to every item of the slot.</summary>
    public IReadOnlyList<PartitionRule> GlobalRules { get; }

    /// <summary>Gets whether the slot moves the item.</summary>
    public bool Admits(ItemKey key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (IsEmpty) return _kind == IOBusKind.Import;
        var match = _rules.Evaluate(key);
        if (_kind == IOBusKind.Export) return match == PartitionMatch.Match;
        return _mode == PartitionMode.Whitelist ? match == PartitionMatch.Match : match == PartitionMatch.NoMatch;
    }
}
