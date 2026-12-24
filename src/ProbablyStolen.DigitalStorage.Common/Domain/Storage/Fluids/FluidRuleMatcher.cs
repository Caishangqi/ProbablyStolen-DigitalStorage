using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Matches a whole incoming batch against a rule slot. A batch matches when it meets every condition; liquids the
/// conditions do not list are allowed, and a slot without conditions takes any liquid. The vector of the whole source
/// is matched before any amount is split off it.
/// </summary>
public static class FluidRuleMatcher
{
    /// <summary>
    /// Gets whether <paramref name="batch"/> matches <paramref name="slot"/>; an empty batch never does, and a slot whose
    /// rule could not be read takes nothing.
    /// </summary>
    public static bool Accepts(FluidRuleSlot slot, FluidMixture batch)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        return !slot.IsDamaged && Accepts(slot.Conditions, batch);
    }

    /// <summary>Gets whether a batch that is not empty meets every condition.</summary>
    public static bool Accepts(IReadOnlyList<FluidCondition> conditions, FluidMixture batch)
    {
        if (conditions == null) throw new ArgumentNullException(nameof(conditions));
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        return !batch.IsEmpty && conditions.All(condition => condition.IsMetBy(batch));
    }
}
