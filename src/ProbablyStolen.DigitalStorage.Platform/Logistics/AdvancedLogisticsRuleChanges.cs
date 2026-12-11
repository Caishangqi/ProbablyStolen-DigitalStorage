using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

internal sealed class AdvancedLogisticsRuleChanges
{
    private readonly AdvancedLogisticsConfigStore _store;
    private readonly CategoryLog _copyLog;
    private readonly CategoryLog _pruneLog;

    internal AdvancedLogisticsRuleChanges(AdvancedLogisticsConfigStore store, CategoryLog copyLog, CategoryLog pruneLog) =>
        (_store, _copyLog, _pruneLog) = (store, copyLog, pruneLog);

    internal bool SaveCopies(IOBusPart part, BusTags expected, BusConfig config, IReadOnlyList<(string Source, string Copy)> copies)
    {
        var bus = part.Bus;
        if (!part.HasTags(expected) || _store.Read(bus).Config is not { } stored) return false;
        var next = stored.CopyRules(copies);
        if (next.Equals(stored)) return part.Save(expected, config);
        if (!_store.TryCommit(bus, next)) return false;
        if (part.Save(expected, config)) return true;

        // New IDs are inert while the base tags are unchanged. If the base write is uncertain, keep their limits.
        if (part.HasTags(expected) && next.Equals(_store.Read(bus).Config) && !_store.TryCommit(bus, stored))
            _copyLog.Warning("bus_quantity_copy_rollback_failed", "Could not remove quantity nodes from an unsuccessful bus copy.");
        return false;
    }

    internal void RulesSaved(GameItem bus, BusConfig config)
    {
        if (_store.Read(bus).Config is not { } stored) return;
        var rules = config.Slots.SelectMany(slot => slot.ItemRules).Select(rule => rule.RuleId).ToHashSet(System.StringComparer.Ordinal);
        var next = stored.Retain(rules.Contains);
        if (!next.Equals(stored) && !_store.TryCommit(bus, next))
            _pruneLog.Warning("bus_quantity_follow_failed", "Quantity limits did not follow the bus's item rules.");
    }
}
