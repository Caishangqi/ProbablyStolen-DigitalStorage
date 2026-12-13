using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Matches a whole incoming batch against a rule slot. The batch must hold exactly the recipe's liquids and meet every
/// condition; the vector of the whole source is matched before any amount is split off it.
/// </summary>
public static class FluidRuleMatcher
{
    /// <summary>Matches <paramref name="batch"/> against <paramref name="slot"/>.</summary>
    public static FluidMatchResult Match(FluidMixture batch, FluidRuleSlot slot)
    {
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        if (batch.IsEmpty)
            return new FluidMatchResult(FluidMatchResult.NoKeys, FluidMatchResult.NoKeys, Array.Empty<FluidCondition>(), true);
        var recipe = new HashSet<FluidKey>(slot.BaseRecipe);
        var extra = batch.Keys.Where(key => !recipe.Contains(key)).ToArray();
        var missing = slot.BaseRecipe.Where(key => batch.Get(key) <= 0).ToArray();
        var failed = slot.Conditions.Where(condition => !condition.IsMetBy(batch)).ToArray();
        return new FluidMatchResult(extra, missing, failed, false);
    }

    /// <summary>Gets whether <paramref name="batch"/> matches <paramref name="slot"/>.</summary>
    public static bool Accepts(FluidRuleSlot slot, FluidMixture batch) => Match(batch, slot).Accepted;
}
