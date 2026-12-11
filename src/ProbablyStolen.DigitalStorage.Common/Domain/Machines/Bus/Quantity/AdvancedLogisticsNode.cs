using System;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>The quantity limits of one item rule, keyed by the rule's stable identifier.</summary>
public sealed class AdvancedLogisticsNode : IEquatable<AdvancedLogisticsNode>
{
    /// <summary>The number of limit kinds a node holds.</summary>
    public const int KindCount = 4;

    private readonly QuantityLimit[] _limits;

    /// <summary>Creates a node.</summary>
    /// <exception cref="ArgumentException">The rule id is empty.</exception>
    public AdvancedLogisticsNode(string ruleId, QuantityLimit sourceFloor = default, QuantityLimit targetCeiling = default,
        QuantityLimit restockThreshold = default, QuantityLimit transferChunk = default)
        : this(ruleId, new[] { sourceFloor, targetCeiling, restockThreshold, transferChunk })
    {
    }

    private AdvancedLogisticsNode(string ruleId, QuantityLimit[] limits)
    {
        if (string.IsNullOrEmpty(ruleId)) throw new ArgumentException("A node needs the rule identifier.", nameof(ruleId));
        RuleId = ruleId;
        _limits = limits;
    }

    /// <summary>Gets the identifier of the item rule the limits belong to.</summary>
    public string RuleId { get; }

    /// <summary>Gets whether no limit is set.</summary>
    public bool IsEmpty => _limits.All(limit => !limit.IsSet);

    /// <summary>Gets whether a limit was added and still waits for a number.</summary>
    public bool HasPending => _limits.Any(limit => limit.IsPending);

    /// <summary>Gets one limit.</summary>
    public QuantityLimit Get(QuantityKind kind) => _limits[Index(kind)];

    /// <summary>Returns a copy with one limit replaced.</summary>
    public AdvancedLogisticsNode With(QuantityKind kind, QuantityLimit limit)
    {
        var limits = (QuantityLimit[])_limits.Clone();
        limits[Index(kind)] = limit;
        return new AdvancedLogisticsNode(RuleId, limits);
    }

    /// <summary>Returns a copy for another rule, as when a rule is copied.</summary>
    public AdvancedLogisticsNode ForRule(string ruleId) => new(ruleId, (QuantityLimit[])_limits.Clone());

    /// <inheritdoc />
    public bool Equals(AdvancedLogisticsNode? other) =>
        other != null && string.Equals(RuleId, other.RuleId, StringComparison.Ordinal) && _limits.SequenceEqual(other._limits);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as AdvancedLogisticsNode);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(RuleId);

    private static int Index(QuantityKind kind)
    {
        var index = (int)kind;
        if (index < 0 || index >= KindCount) throw new ArgumentOutOfRangeException(nameof(kind));
        return index;
    }
}
