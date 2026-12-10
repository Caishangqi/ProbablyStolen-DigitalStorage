using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Whether the items of a storage cell follow the game's cycles. Cells are frozen unless a registered flow rule says
/// otherwise. Published once when the content registries freeze, so every scan of a session uses the same rules.
/// </summary>
internal static class StoredCellCycle
{
    private static volatile Rule[] _rules = Array.Empty<Rule>();

    internal static void Publish(IEnumerable<(string Id, Func<GameItem, bool> Flows)> rules)
    {
        if (rules == null) throw new ArgumentNullException(nameof(rules));
        _rules = rules.Select(rule => new Rule(rule.Id, rule.Flows ?? throw new ArgumentException("A flow rule is required.", nameof(rules))))
            .ToArray();
    }

    internal static void Reset() => _rules = Array.Empty<Rule>();

    /// <summary>Gets whether any rule lets the cell's items follow the game's cycles. A rule that throws counts as frozen.</summary>
    internal static bool Flows(GameItem cell)
    {
        foreach (var rule in _rules)
        {
            try
            {
                if (rule.Flows(cell)) return true;
            }
            catch (Exception error)
            {
                if (rule.ReportOnce())
                    PlatformLogs.Current?.Storage.Warning("stored_cycle_rule_failed",
                        $"flow rule {rule.Id} failed and counts as frozen ({error.GetType().Name}).");
            }
        }

        return false;
    }

    private sealed class Rule
    {
        private int _reported;

        internal Rule(string id, Func<GameItem, bool> flows)
        {
            Id = id;
            Flows = flows;
        }

        internal string Id { get; }
        internal Func<GameItem, bool> Flows { get; }

        internal bool ReportOnce() => System.Threading.Interlocked.Exchange(ref _reported, 1) == 0;
    }
}
