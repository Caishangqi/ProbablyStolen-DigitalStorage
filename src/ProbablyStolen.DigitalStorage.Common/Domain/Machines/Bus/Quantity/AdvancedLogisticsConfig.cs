using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>The quantity limits of every item rule of one bus, keyed by rule identifier in ordinal order.</summary>
public sealed class AdvancedLogisticsConfig : IEquatable<AdvancedLogisticsConfig>
{
    private readonly SortedDictionary<string, AdvancedLogisticsNode> _nodes;

    private AdvancedLogisticsConfig(SortedDictionary<string, AdvancedLogisticsNode> nodes) => _nodes = nodes;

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

    /// <summary>Gets the nodes in rule identifier order.</summary>
    public IEnumerable<AdvancedLogisticsNode> Nodes => _nodes.Values;

    /// <summary>Gets the number of nodes.</summary>
    public int Count => _nodes.Count;

    /// <summary>Finds the node of a rule.</summary>
    public bool TryGet(string ruleId, out AdvancedLogisticsNode node) => _nodes.TryGetValue(ruleId, out node!);

    /// <summary>Gets the node of a rule, or an empty node for a rule without limits.</summary>
    public AdvancedLogisticsNode NodeOf(string ruleId) => TryGet(ruleId, out var node) ? node : new AdvancedLogisticsNode(ruleId);

    /// <summary>Returns a copy with a node replaced; a node without limits removes the rule's node.</summary>
    public AdvancedLogisticsConfig With(AdvancedLogisticsNode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        var map = new SortedDictionary<string, AdvancedLogisticsNode>(_nodes, StringComparer.Ordinal);
        if (node.IsEmpty) map.Remove(node.RuleId);
        else map[node.RuleId] = node;
        return new AdvancedLogisticsConfig(map);
    }

    /// <summary>
    /// Returns a copy where each copied rule has the limits of its source. A copy that already has limits keeps them.
    /// </summary>
    public AdvancedLogisticsConfig CopyRules(IEnumerable<(string Source, string Copy)> copies)
    {
        if (copies == null) throw new ArgumentNullException(nameof(copies));
        var config = this;
        foreach (var (source, copy) in copies)
            if (config.TryGet(source, out var node) && !config.TryGet(copy, out _)) config = config.With(node.ForRule(copy));
        return config;
    }

    /// <summary>Returns a copy without the nodes of rules that <paramref name="keep"/> rejects.</summary>
    public AdvancedLogisticsConfig Retain(Func<string, bool> keep)
    {
        if (keep == null) throw new ArgumentNullException(nameof(keep));
        if (_nodes.Keys.All(keep)) return this;
        return new AdvancedLogisticsConfig(new SortedDictionary<string, AdvancedLogisticsNode>(
            _nodes.Where(entry => keep(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value), StringComparer.Ordinal));
    }

    /// <inheritdoc />
    public bool Equals(AdvancedLogisticsConfig? other) => other != null && _nodes.Values.SequenceEqual(other._nodes.Values);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as AdvancedLogisticsConfig);

    /// <inheritdoc />
    public override int GetHashCode() => _nodes.Count;
}
