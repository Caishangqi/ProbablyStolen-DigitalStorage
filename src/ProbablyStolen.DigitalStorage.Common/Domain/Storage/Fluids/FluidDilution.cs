using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>One liquid whose share a deposit would shift noticeably.</summary>
public sealed class FluidDilutionWarning
{
    internal FluidDilutionWarning(FluidKey key, int beforePpm, int afterPpm, int incomingPpm)
    {
        Key = key;
        BeforePartsPerMillion = beforePpm;
        AfterPartsPerMillion = afterPpm;
        IncomingPartsPerMillion = incomingPpm;
    }

    /// <summary>Gets the liquid.</summary>
    public FluidKey Key { get; }

    /// <summary>Gets its share of the bucket before the deposit.</summary>
    public int BeforePartsPerMillion { get; }

    /// <summary>Gets its share of the bucket after the deposit.</summary>
    public int AfterPartsPerMillion { get; }

    /// <summary>Gets its share of the incoming liquid.</summary>
    public int IncomingPartsPerMillion { get; }
}

/// <summary>
/// Flags liquids whose share in the incoming batch differs from their share in the bucket by more than the threshold.
/// A warning never blocks the deposit, and an empty bucket has nothing to dilute.
/// </summary>
public static class FluidDilution
{
    /// <summary>The default warning threshold: five percentage points.</summary>
    public const int DefaultThresholdPpm = 50_000;

    /// <summary>Gets the share shifts of a deposit of <paramref name="incoming"/> into <paramref name="bucket"/>.</summary>
    public static IReadOnlyList<FluidDilutionWarning> Warnings(FluidMixture bucket, FluidMixture incoming,
        int thresholdPpm = DefaultThresholdPpm)
    {
        if (bucket == null) throw new ArgumentNullException(nameof(bucket));
        if (incoming == null) throw new ArgumentNullException(nameof(incoming));
        if (bucket.IsEmpty || incoming.IsEmpty) return Array.Empty<FluidDilutionWarning>();
        var mixed = bucket.Plus(incoming);
        var warnings = new List<FluidDilutionWarning>();
        foreach (var key in mixed.Keys)
        {
            var before = Share(bucket, key);
            var arriving = Share(incoming, key);
            if (Math.Abs(arriving - before) > thresholdPpm)
                warnings.Add(new FluidDilutionWarning(key, before, Share(mixed, key), arriving));
        }

        return warnings;
    }

    /// <summary>Gets a liquid's share of a mixture in parts per million, rounded half up.</summary>
    public static int Share(FluidMixture mixture, FluidKey key) =>
        mixture.IsEmpty ? 0 : FluidCondition.PartsPerMillionOf(mixture.Get(key), mixture.Total);
}
