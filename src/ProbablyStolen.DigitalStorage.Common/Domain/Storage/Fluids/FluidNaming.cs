using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Picks the liquids a fluid name lists. The text itself is built by the caller from localized liquid names, so the
/// same choice serves every language.
/// </summary>
public static class FluidNaming
{
    /// <summary>
    /// Gets up to <paramref name="max"/> liquids of <paramref name="mixture"/>, largest amount first; equal amounts
    /// follow liquid order so the name does not flicker.
    /// </summary>
    public static IReadOnlyList<FluidKey> Leading(FluidMixture mixture, int max)
    {
        if (mixture == null) throw new ArgumentNullException(nameof(mixture));
        if (max < 1) throw new ArgumentOutOfRangeException(nameof(max), max, "A name lists at least one liquid.");
        return mixture.Components.OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key)
            .Take(max).Select(entry => entry.Key).ToArray();
    }

    /// <summary>
    /// Gets the liquids the terminal names a slot after: the leading liquids of the bucket when automatic naming is on
    /// and the bucket holds liquid, otherwise none, meaning the slot's manual name is shown.
    /// </summary>
    public static IReadOnlyList<FluidKey> TerminalNameComponents(FluidRuleSlot slot, FluidMixture bucket)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        if (bucket == null) throw new ArgumentNullException(nameof(bucket));
        return slot.AutoNameEnabled && !bucket.IsEmpty ? Leading(bucket, slot.AutoNameMax) : Array.Empty<FluidKey>();
    }

    /// <summary>Gets the liquid a new partition is named after: the sample's largest.</summary>
    public static FluidKey DefaultPartitionComponent(FluidMixture sample)
    {
        if (sample == null || sample.IsEmpty) throw new ArgumentException("An empty sample has no name.", nameof(sample));
        return Leading(sample, 1)[0];
    }
}
