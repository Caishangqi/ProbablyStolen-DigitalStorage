using System;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Matches a whole incoming batch against a rule slot. A batch matches when it meets every condition; liquids the
/// conditions do not list are allowed, and a slot without conditions takes any liquid. The vector of the whole source
/// is matched before any amount is split off it.
/// </summary>
public static class FluidRuleMatcher
{
    /// <summary>Gets whether <paramref name="batch"/> matches <paramref name="slot"/>; an empty batch never does.</summary>
    public static bool Accepts(FluidRuleSlot slot, FluidMixture batch)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        return !batch.IsEmpty && slot.Conditions.All(condition => condition.IsMetBy(batch));
    }
}
