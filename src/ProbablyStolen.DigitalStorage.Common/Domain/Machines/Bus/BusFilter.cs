using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Decides which items one bus slot moves. Item rules and global rules combine with OR. An item whose result is
/// unknown stays where it is in either mode, because moving is the action that cannot be taken back by the bus.
/// </summary>
public sealed class BusFilter
{
    private readonly PartitionMode _mode;
    private readonly RulePartitionList _rules;

    /// <summary>Creates the filter of one slot configuration.</summary>
    public BusFilter(ImportBusSlotConfig slot, IItemAttributeSource attributes)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        _mode = slot.Mode;
        _rules = new RulePartitionList(slot.ItemRules.Concat(slot.GlobalRules), attributes);
    }

    /// <summary>Gets whether the slot has no rules and therefore moves every item.</summary>
    public bool MovesEverything => _rules.IsEmpty();

    /// <summary>Gets whether the slot moves the item.</summary>
    public bool Admits(ItemKey key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (_rules.IsEmpty()) return true;
        var match = _rules.Evaluate(key);
        return _mode == PartitionMode.Whitelist ? match == PartitionMatch.Match : match == PartitionMatch.NoMatch;
    }
}
