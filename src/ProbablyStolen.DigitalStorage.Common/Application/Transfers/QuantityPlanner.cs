using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>How many units one visit may move under a quantity policy, and whether refilling is under way.</summary>
public readonly struct QuantityPlan
{
    internal QuantityPlan(long allowed, bool restocking, QuantityStop stop)
    {
        Allowed = allowed;
        Restocking = restocking;
        Stop = stop;
    }

    /// <summary>Gets the most units the visit may move; <see cref="long.MaxValue"/> when nothing limits it.</summary>
    public long Allowed { get; }

    /// <summary>Gets whether the target is being refilled, to remember until the next visit.</summary>
    public bool Restocking { get; }

    /// <summary>Gets which limit set <see cref="Allowed"/> to zero, or <see cref="QuantityStop.None"/>.</summary>
    public QuantityStop Stop { get; }
}

/// <summary>Which quantity limit stopped an item.</summary>
public enum QuantityStop
{
    /// <summary>The item may move.</summary>
    None,

    /// <summary>The rule moves nothing until the player fixes its limits.</summary>
    Blocked,

    /// <summary>The source is down to what it keeps.</summary>
    SourceFloor,

    /// <summary>The target holds its ceiling, or has not yet dropped below the refill threshold.</summary>
    TargetLevel,
}

/// <summary>
/// Turns a quantity policy and the current units of an item id into the units one visit may move. With a refill
/// threshold L and a ceiling H, refilling starts once the target is below L and stops at H; between them it goes on
/// only if it was already under way. A threshold alone fills up to itself; a ceiling alone fills up to itself.
/// </summary>
public static class QuantityPlanner
{
    /// <summary>The localization key of a slot whose target reached its quantity limit.</summary>
    public const string TargetLevelReason = "bus_quantity_target_level";

    /// <summary>The localization key of a slot whose quantity limits wait for the player.</summary>
    public const string BlockedReason = "bus_quantity_blocked";

    /// <summary>
    /// Gets whether the target holds the level refilling stops at, so a visit that moved it there ends the refill.
    /// </summary>
    public static bool IsFilled(BusQuantityPolicy policy, long targetUnits)
    {
        if (policy == null) throw new ArgumentNullException(nameof(policy));
        return policy.ReadsTarget && targetUnits >= (policy.TargetCeiling ?? policy.RestockThreshold!.Value);
    }

    /// <summary>Plans one visit.</summary>
    /// <param name="policy">The merged policy of the item.</param>
    /// <param name="sourceUnits">The source's units of the item id, or null to leave the source floor to the caller.</param>
    /// <param name="targetUnits">The target's units of the item id; ignored when the policy does not read the target.</param>
    /// <param name="restocking">Whether refilling was under way after the previous visit.</param>
    public static QuantityPlan Plan(BusQuantityPolicy policy, long? sourceUnits, long targetUnits, bool restocking)
    {
        if (policy == null) throw new ArgumentNullException(nameof(policy));
        if (policy.IsBlocked) return new QuantityPlan(0, false, QuantityStop.Blocked);
        if (IsFilled(policy, targetUnits)) return new QuantityPlan(0, false, QuantityStop.TargetLevel);
        var allowed = policy.TransferChunk ?? long.MaxValue;
        if (sourceUnits.HasValue && policy.SourceFloor is { } floor)
        {
            var above = Math.Max(0, sourceUnits.Value - floor);
            if (above == 0) return new QuantityPlan(0, restocking, QuantityStop.SourceFloor);
            allowed = Math.Min(allowed, above);
        }

        if (!policy.ReadsTarget) return new QuantityPlan(allowed, false, QuantityStop.None);
        var stopAt = (long)(policy.TargetCeiling ?? policy.RestockThreshold!.Value);
        var startBelow = Math.Min(policy.RestockThreshold ?? stopAt, stopAt);
        var filling = targetUnits < stopAt && (restocking || targetUnits < startBelow);
        if (!filling) return new QuantityPlan(0, false, QuantityStop.TargetLevel);
        return new QuantityPlan(Math.Min(allowed, stopAt - Math.Max(0, targetUnits)), true, QuantityStop.None);
    }
}
