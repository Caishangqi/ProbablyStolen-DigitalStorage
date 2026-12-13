using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// The shares one recipe liquid may have under a slot's conditions, in parts per million. The lower bound is always
/// exclusive, since a recipe liquid must be present; the upper bound is exclusive only when a Below condition sets it.
/// </summary>
public sealed class FluidShareRange
{
    internal FluidShareRange(FluidKey key, int lower, int upper, bool upperInclusive)
    {
        Key = key;
        Lower = lower;
        Upper = upper;
        UpperInclusive = upperInclusive;
    }

    /// <summary>Gets the liquid.</summary>
    public FluidKey Key { get; }

    /// <summary>Gets the share the liquid must exceed.</summary>
    public int Lower { get; }

    /// <summary>Gets the share the liquid may not exceed, or must stay below when <see cref="UpperInclusive"/> is false.</summary>
    public int Upper { get; }

    /// <summary>Gets whether the liquid may reach <see cref="Upper"/>.</summary>
    public bool UpperInclusive { get; }

    /// <summary>Gets whether some share satisfies this liquid's own conditions.</summary>
    public bool IsOpen => Lower < Upper;
}

/// <summary>What batches a rule slot can accept: each recipe liquid's share range, and whether any batch fits them all.</summary>
public sealed class FluidRuleRange
{
    private FluidRuleRange(IReadOnlyList<FluidShareRange> shares, bool feasible)
    {
        Shares = shares;
        IsFeasible = feasible;
    }

    /// <summary>Gets the share range of each recipe liquid, in recipe order.</summary>
    public IReadOnlyList<FluidShareRange> Shares { get; }

    /// <summary>
    /// Gets whether some batch of the recipe meets every condition: each range is open and the shares can add up to
    /// the whole batch.
    /// </summary>
    public bool IsFeasible { get; }

    /// <summary>Works out the ranges of <paramref name="recipe"/> under <paramref name="conditions"/>.</summary>
    public static FluidRuleRange Of(IReadOnlyList<FluidKey> recipe, IEnumerable<FluidCondition> conditions)
    {
        if (recipe == null) throw new ArgumentNullException(nameof(recipe));
        var list = (conditions ?? throw new ArgumentNullException(nameof(conditions))).ToArray();
        var shares = recipe.Select(key =>
        {
            var own = list.Where(condition => condition.Key.Equals(key)).ToArray();
            var lower = own.Where(condition => condition.Kind == FluidConditionKind.Above)
                .Select(condition => condition.PartsPerMillion).DefaultIfEmpty(0).Max();
            var below = own.Where(condition => condition.Kind == FluidConditionKind.Below)
                .Select(condition => condition.PartsPerMillion).ToArray();
            return below.Length == 0
                ? new FluidShareRange(key, lower, FluidCondition.Million, true)
                : new FluidShareRange(key, lower, below.Min(), false);
        }).ToArray();
        // Shares are real numbers, so strict bounds leave room as long as the sums straddle the whole batch.
        var lowerSum = shares.Sum(share => (long)share.Lower);
        var upperSum = shares.Sum(share => (long)share.Upper);
        var feasible = recipe.Count > 0 && shares.All(share => share.IsOpen) && lowerSum < FluidCondition.Million &&
            (upperSum > FluidCondition.Million || upperSum == FluidCondition.Million && shares.All(share => share.UpperInclusive));
        return new FluidRuleRange(shares, feasible);
    }

    /// <summary>Works out the ranges of a slot.</summary>
    public static FluidRuleRange Of(FluidRuleSlot slot) =>
        Of((slot ?? throw new ArgumentNullException(nameof(slot))).BaseRecipe, slot.Conditions);
}
