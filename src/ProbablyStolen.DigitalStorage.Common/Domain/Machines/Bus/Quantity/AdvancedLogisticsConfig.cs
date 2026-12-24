using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>
/// The quantity limits of every rule of one bus, keyed by rule identifier in ordinal order. Limits that cannot be read
/// block only their own rule and stay saved until the player resets them.
/// </summary>
public sealed class AdvancedLogisticsConfig : IEquatable<AdvancedLogisticsConfig>
{
    private readonly SortedDictionary<string, AdvancedLogisticsNode> _nodes;

    private AdvancedLogisticsConfig(SortedDictionary<string, AdvancedLogisticsNode> nodes, IReadOnlyList<UnreadLimits>? unread = null) =>
        (_nodes, Unread) = (nodes, unread ?? Array.Empty<UnreadLimits>());

    /// <summary>Gets a configuration without limits.</summary>
    public static AdvancedLogisticsConfig Empty { get; } = new(new SortedDictionary<string, AdvancedLogisticsNode>(StringComparer.Ordinal));

    /// <summary>Creates a configuration. Nodes without limits are left out.</summary>
    /// <exception cref="ArgumentException">Two nodes name the same rule.</exception>
    public static AdvancedLogisticsConfig Of(IEnumerable<AdvancedLogisticsNode> nodes)
    {
        if (nodes == null) throw new ArgumentNullException(nameof(nodes));
        var map = new SortedDictionary<string, AdvancedLogisticsNode>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (node == null) throw new ArgumentException("A node cannot be null.", nameof(nodes));
            if (map.ContainsKey(node.RuleId)) throw new ArgumentException("A rule has one node.", nameof(nodes));
            if (!node.IsEmpty) map.Add(node.RuleId, node);
        }

        return new AdvancedLogisticsConfig(map);
    }

    internal static AdvancedLogisticsConfig Of(IEnumerable<AdvancedLogisticsNode> nodes, IEnumerable<UnreadLimits> unread) =>
        new(Of(nodes)._nodes, unread.ToArray());

    /// <summary>Gets the saved lines that could not be read.</summary>
    internal IReadOnlyList<UnreadLimits> Unread { get; }

    /// <summary>
    /// Gets whether the limits of a rule are saved but cannot be read. A line that names no rule might belong to any rule
    /// without limits of its own, so it counts for each of those.
    /// </summary>
    public bool IsUnread(string ruleId) => Unread.Count != 0 && !_nodes.ContainsKey(ruleId) &&
        Unread.Any(line => line.RuleId == null || string.Equals(line.RuleId, ruleId, StringComparison.Ordinal));

    /// <summary>
    /// Returns a copy in which a rule whose limits could not be read has none. The other <paramref name="rules"/> that a
    /// line without a rule may concern stay blocked until each is reset too.
    /// </summary>
    public AdvancedLogisticsConfig Reset(string ruleId, IEnumerable<string> rules)
    {
        if (rules == null) throw new ArgumentNullException(nameof(rules));
        var kept = Unread.Where(line => line.RuleId != null && !string.Equals(line.RuleId, ruleId, StringComparison.Ordinal)).ToList();
        if (Unread.Any(line => line.RuleId == null))
            kept.AddRange(rules.Distinct(StringComparer.Ordinal)
                .Where(id => !string.Equals(id, ruleId, StringComparison.Ordinal) && IsUnread(id) && kept.All(line => line.RuleId != id))
                .Select(UnreadLimits.Lost).ToArray());
        return new AdvancedLogisticsConfig(_nodes, kept);
    }

    /// <summary>Gets the nodes in rule identifier order.</summary>
    public IEnumerable<AdvancedLogisticsNode> Nodes => _nodes.Values;

    /// <summary>Gets the number of nodes.</summary>
    public int Count => _nodes.Count;

    /// <summary>Finds the node of a rule.</summary>
    public bool TryGet(string ruleId, out AdvancedLogisticsNode node) => _nodes.TryGetValue(ruleId, out node!);

    /// <summary>Returns a copy with a node replaced; a node without limits removes the rule's node.</summary>
    public AdvancedLogisticsConfig With(AdvancedLogisticsNode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        var map = new SortedDictionary<string, AdvancedLogisticsNode>(_nodes, StringComparer.Ordinal);
        if (node.IsEmpty) map.Remove(node.RuleId);
        else map[node.RuleId] = node;
        return new AdvancedLogisticsConfig(map, Unread.Where(line => !string.Equals(line.RuleId, node.RuleId, StringComparison.Ordinal)).ToArray());
    }

    /// <summary>
    /// Returns a copy where each copied rule has the limits of its source. A copy that already has limits keeps
    /// them, and a copy of a rule whose limits cannot be read is blocked like its source.
    /// </summary>
    public AdvancedLogisticsConfig CopyRules(IEnumerable<(string Source, string Copy)> copies)
    {
        if (copies == null) throw new ArgumentNullException(nameof(copies));
        var config = this;
        foreach (var (source, copy) in copies)
        {
            if (config.TryGet(copy, out _)) continue;
            if (config.TryGet(source, out var node)) config = config.With(node.ForRule(copy));
            else
            {
                var unread = config.Unread.Where(line => string.Equals(line.RuleId, source, StringComparison.Ordinal)).ToArray();
                if (unread.Length != 0)
                    config = new AdvancedLogisticsConfig(config._nodes, config.Unread.Concat(unread.Select(line => line.ForRule(copy))).ToArray());
            }
        }
        return config;
    }

    /// <summary>Returns a copy without the nodes of rules that <paramref name="keep"/> rejects.</summary>
    public AdvancedLogisticsConfig Retain(Func<string, bool> keep)
    {
        if (keep == null) throw new ArgumentNullException(nameof(keep));
        var unread = Unread.Where(line => line.RuleId == null || keep(line.RuleId)).ToArray();
        if (_nodes.Keys.All(keep) && unread.Length == Unread.Count) return this;
        return new AdvancedLogisticsConfig(new SortedDictionary<string, AdvancedLogisticsNode>(
            _nodes.Where(entry => keep(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value), StringComparer.Ordinal), unread);
    }

    /// <inheritdoc />
    public bool Equals(AdvancedLogisticsConfig? other) => other != null && _nodes.Values.SequenceEqual(other._nodes.Values) &&
        Unread.Select(line => line.Line).SequenceEqual(other.Unread.Select(line => line.Line), StringComparer.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as AdvancedLogisticsConfig);

    /// <inheritdoc />
    public override int GetHashCode() => _nodes.Count;
}
