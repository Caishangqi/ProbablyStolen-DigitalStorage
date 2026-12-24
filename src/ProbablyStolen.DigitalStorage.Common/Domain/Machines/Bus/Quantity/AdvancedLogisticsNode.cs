using System;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>The quantity limits of one item or fluid rule, keyed by the rule's stable identifier.</summary>
public sealed class AdvancedLogisticsNode : IEquatable<AdvancedLogisticsNode>
{
    /// <summary>The number of limit kinds a node holds.</summary>
    public const int KindCount = 4;

    /// <summary>The number of limit kinds of a fluid rule, which has no transfer chunk.</summary>
    public const int FluidKindCount = 3;

    private readonly QuantityLimit[] _limits;
    // One unit per limit of a fluid rule; null for an item rule.
    private readonly FluidVolumeUnit[]? _units;

    /// <summary>Creates a node.</summary>
    /// <exception cref="ArgumentException">The rule id is empty.</exception>
    public AdvancedLogisticsNode(string ruleId, QuantityLimit sourceFloor = default, QuantityLimit targetCeiling = default,
        QuantityLimit restockThreshold = default, QuantityLimit transferChunk = default)
        : this(ruleId, null, new[] { sourceFloor, targetCeiling, restockThreshold, transferChunk })
    {
    }

    private AdvancedLogisticsNode(string ruleId, FluidVolumeUnit[]? units, QuantityLimit[] limits)
    {
        if (string.IsNullOrEmpty(ruleId)) throw new ArgumentException("A node needs the rule identifier.", nameof(ruleId));
        if (units == null && limits.Any(limit => limit.Value > QuantityLimit.Max))
            throw new ArgumentOutOfRangeException(nameof(limits), "An item limit is a number of units.");
        RuleId = ruleId;
        _limits = limits;
        // A limit that is not set has no unit of its own, so adding it again starts from the default.
        _units = units?.Select((unit, kind) => limits[kind].IsSet ? unit : FluidVolumeUnit.Millilitre).ToArray();
    }

    /// <summary>Creates the node of a fluid rule, whose limits are volumes shown in millilitres until another unit is chosen.</summary>
    public static AdvancedLogisticsNode ForFluid(string ruleId, QuantityLimit sourceFloor = default,
        QuantityLimit targetCeiling = default, QuantityLimit restockThreshold = default) =>
        new(ruleId, new FluidVolumeUnit[KindCount], new[] { sourceFloor, targetCeiling, restockThreshold, QuantityLimit.Unset });

    /// <summary>Gets whether the limits are volumes of a fluid rule.</summary>
    public bool IsFluid => _units != null;

    /// <summary>Gets whether the rule can have a limit of this kind.</summary>
    public bool Supports(QuantityKind kind) => Index(kind) < (IsFluid ? FluidKindCount : KindCount);

    /// <summary>Gets the identifier of the rule the limits belong to.</summary>
    public string RuleId { get; }

    /// <summary>Gets whether no limit is set.</summary>
    public bool IsEmpty => _limits.All(limit => !limit.IsSet);

    /// <summary>Gets whether a limit was added and still waits for a number.</summary>
    public bool HasPending => _limits.Any(limit => limit.IsPending);

    /// <summary>Gets one limit.</summary>
    public QuantityLimit Get(QuantityKind kind) => _limits[Index(kind)];

    /// <summary>Gets the unit a limit of a fluid rule is shown in, or null for an item rule.</summary>
    public FluidVolumeUnit? UnitOf(QuantityKind kind) => _units?[Index(kind)];

    /// <summary>Returns a copy with one limit replaced.</summary>
    public AdvancedLogisticsNode With(QuantityKind kind, QuantityLimit limit)
    {
        if (!Supports(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        var limits = (QuantityLimit[])_limits.Clone();
        limits[Index(kind)] = limit;
        return new AdvancedLogisticsNode(RuleId, _units, limits);
    }

    /// <summary>Returns a copy with another unit for one volume limit; the volume itself stays the same.</summary>
    public AdvancedLogisticsNode With(QuantityKind kind, FluidVolumeUnit unit)
    {
        if (_units == null) throw new InvalidOperationException("Item limits have no unit.");
        if (!Supports(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (!Enum.IsDefined(typeof(FluidVolumeUnit), unit)) throw new ArgumentOutOfRangeException(nameof(unit));
        var units = (FluidVolumeUnit[])_units.Clone();
        units[Index(kind)] = unit;
        return new AdvancedLogisticsNode(RuleId, units, _limits);
    }

    /// <summary>Returns a copy for another rule, as when a rule is copied.</summary>
    public AdvancedLogisticsNode ForRule(string ruleId) => new(ruleId, _units, (QuantityLimit[])_limits.Clone());

    /// <inheritdoc />
    public bool Equals(AdvancedLogisticsNode? other) =>
        other != null && string.Equals(RuleId, other.RuleId, StringComparison.Ordinal) &&
        _limits.SequenceEqual(other._limits) && (_units == null ? other._units == null : other._units != null && _units.SequenceEqual(other._units));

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
