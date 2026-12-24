using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>The conditions a fluid rule can take over from its sample.</summary>
public static class FluidSampleConditions
{
    private const int Percent = FluidCondition.Million / 100;
    private const int Margin = 5 * Percent;

    /// <summary>
    /// Offers one range per liquid of a sample, largest share first: its share with five percentage points of room on
    /// either side, widened to whole percentages. Conditions the rule already has are left out.
    /// </summary>
    public static IReadOnlyList<FluidCondition> Shares(FluidMixture sample, IEnumerable<FluidCondition> present)
    {
        if (sample == null) throw new ArgumentNullException(nameof(sample));
        if (present == null) throw new ArgumentNullException(nameof(present));
        return FluidNaming.Leading(sample, int.MaxValue).Select(key =>
        {
            var share = FluidCondition.PartsPerMillionOf(sample.Get(key), sample.Total);
            var lower = Math.Max(0, share - Margin) / Percent * Percent;
            var upper = Math.Min(FluidCondition.Million, (share + Margin + Percent - 1) / Percent * Percent);
            return new FluidCondition(key, PartitionOperator.Range, lower, upper);
        }).Except(present).ToArray();
    }
}
