using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>
/// The quantity limits of one move: those of every item rule that matches the item, merged, or those of one fluid rule
/// in microlitres. A blocked policy moves nothing: a rule still waits for a number, its limits conflict, or the stored
/// limits cannot be read.
/// </summary>
public sealed class BusQuantityPolicy : IEquatable<BusQuantityPolicy>
{
    private BusQuantityPolicy(bool blocked, long? sourceFloor, long? targetCeiling, long? restockThreshold, long? transferChunk)
    {
        IsBlocked = blocked;
        SourceFloor = sourceFloor;
        TargetCeiling = targetCeiling;
        RestockThreshold = restockThreshold;
        TransferChunk = transferChunk;
    }

    /// <summary>Gets a policy without limits.</summary>
    public static BusQuantityPolicy Unlimited { get; } = new(false, null, null, null, null);

    /// <summary>Gets a policy that moves nothing.</summary>
    public static BusQuantityPolicy Blocked { get; } = new(true, null, null, null, null);

    /// <summary>Gets whether the item moves nothing.</summary>
    public bool IsBlocked { get; }

    /// <summary>Gets the units the source keeps, or null.</summary>
    public long? SourceFloor { get; }

    /// <summary>Gets the most units the target holds, or null.</summary>
    public long? TargetCeiling { get; }

    /// <summary>Gets the target level below which refilling starts, or null.</summary>
    public long? RestockThreshold { get; }

    /// <summary>Gets the most units one visit moves, or null.</summary>
    public long? TransferChunk { get; }

    /// <summary>Gets whether the policy reads the target's units.</summary>
    public bool ReadsTarget => !IsBlocked && (TargetCeiling.HasValue || RestockThreshold.HasValue);

    /// <summary>Gets whether the policy limits anything.</summary>
    public bool IsUnlimited => !IsBlocked && !SourceFloor.HasValue && !ReadsTarget && !TransferChunk.HasValue;

    /// <summary>
    /// Gets the policy without its transfer chunk. The chunk only spaces out visits, so a visit that cannot move even
    /// one whole root inside its chunk may move one root under the remaining limits.
    /// </summary>
    public BusQuantityPolicy WithoutChunk() => IsBlocked || !TransferChunk.HasValue
        ? this
        : new BusQuantityPolicy(false, SourceFloor, TargetCeiling, RestockThreshold, null);

    /// <summary>Gets the policy of one rule's limits; a node with an issue is blocked.</summary>
    public static BusQuantityPolicy From(AdvancedLogisticsNode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        if (QuantityValidator.Validate(node) != QuantityIssue.None) return Blocked;
        return new BusQuantityPolicy(false, node.Get(QuantityKind.SourceFloor).Value, node.Get(QuantityKind.TargetCeiling).Value,
            node.Get(QuantityKind.RestockThreshold).Value, node.Get(QuantityKind.TransferChunk).Value);
    }

    /// <summary>
    /// Merges two policies into the stricter one: the larger source floor and the smaller ceiling, threshold and chunk.
    /// The result does not depend on which rule comes first.
    /// </summary>
    public BusQuantityPolicy Intersect(BusQuantityPolicy other)
    {
        if (other == null) throw new ArgumentNullException(nameof(other));
        if (IsBlocked || other.IsBlocked) return Blocked;
        if (other.IsUnlimited) return this;
        if (IsUnlimited) return other;
        return new BusQuantityPolicy(false, Max(SourceFloor, other.SourceFloor), Min(TargetCeiling, other.TargetCeiling),
            Min(RestockThreshold, other.RestockThreshold), Min(TransferChunk, other.TransferChunk));
    }

    /// <summary>
    /// Gets the merged policy of every item rule that matches the item. Global rules carry no limits, so an item
    /// admitted only by them is not limited.
    /// </summary>
    public static BusQuantityPolicy ForItem(IReadOnlyList<PartitionRule> itemRules, ItemAttributeSet attributes,
        IBusQuantityPolicySource policies)
    {
        if (itemRules == null) throw new ArgumentNullException(nameof(itemRules));
        if (attributes == null) throw new ArgumentNullException(nameof(attributes));
        if (policies == null) throw new ArgumentNullException(nameof(policies));
        var merged = Unlimited;
        foreach (var rule in itemRules)
            if (rule.Evaluate(attributes) == PartitionMatch.Match) merged = merged.Intersect(policies.PolicyOf(rule.RuleId));
        return merged;
    }

    /// <inheritdoc />
    public bool Equals(BusQuantityPolicy? other) => other != null && IsBlocked == other.IsBlocked &&
        SourceFloor == other.SourceFloor && TargetCeiling == other.TargetCeiling &&
        RestockThreshold == other.RestockThreshold && TransferChunk == other.TransferChunk;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as BusQuantityPolicy);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(IsBlocked, SourceFloor, TargetCeiling, RestockThreshold, TransferChunk);

    private static long? Max(long? left, long? right) => left.HasValue && right.HasValue ? Math.Max(left.Value, right.Value) : left ?? right;

    private static long? Min(long? left, long? right) => left.HasValue && right.HasValue ? Math.Min(left.Value, right.Value) : left ?? right;
}

/// <summary>The quantity policies of one bus's rules, read once for a run.</summary>
public interface IBusQuantityPolicySource
{
    /// <summary>Gets the policy of one rule; a rule without limits is unlimited.</summary>
    BusQuantityPolicy PolicyOf(string ruleId);
}

/// <summary>Policies read from a bus's stored limits.</summary>
public sealed class BusQuantityPolicySource : IBusQuantityPolicySource
{
    private readonly AdvancedLogisticsConfig? _config;
    private readonly bool _unreadable;

    private BusQuantityPolicySource(AdvancedLogisticsConfig? config, bool unreadable)
    {
        _config = config;
        _unreadable = unreadable;
    }

    /// <summary>Gets a source where no rule has limits.</summary>
    public static IBusQuantityPolicySource Unlimited { get; } = new BusQuantityPolicySource(null, false);

    /// <summary>Gets a source over stored limits; a rule whose limits cannot be read is blocked.</summary>
    public static IBusQuantityPolicySource Of(AdvancedLogisticsConfig config) =>
        new BusQuantityPolicySource(config ?? throw new ArgumentNullException(nameof(config)), false);

    /// <summary>
    /// Gets a source for a bus whose limits could not be fetched at all. Every rule is blocked: there may be limits for any of
    /// them, and moving without them could overfill a target or empty a source.
    /// </summary>
    public static IBusQuantityPolicySource Unreadable { get; } = new BusQuantityPolicySource(null, true);

    /// <inheritdoc />
    public BusQuantityPolicy PolicyOf(string ruleId)
    {
        if (_unreadable || _config?.IsUnread(ruleId) == true) return BusQuantityPolicy.Blocked;
        return _config != null && _config.TryGet(ruleId, out var node) ? BusQuantityPolicy.From(node) : BusQuantityPolicy.Unlimited;
    }
}
