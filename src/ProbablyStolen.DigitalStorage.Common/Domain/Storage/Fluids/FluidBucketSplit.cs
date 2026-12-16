using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// How a slot's liquid lies in its buckets: spread as evenly as the microlitres allow over the fewest buckets of at most
/// <see cref="FluidBucketCapacity.SafeMaximum"/>, every bucket with the slot's temperature and labels. The parts always
/// add up to the slot's contents exactly.
/// </summary>
public static class FluidBucketSplit
{
    /// <summary>Gets how many buckets hold <paramref name="microlitres"/>; none for an empty slot.</summary>
    public static int CountFor(long microlitres)
    {
        if (microlitres < 0) throw new ArgumentOutOfRangeException(nameof(microlitres));
        return microlitres == 0 ? 0 : checked((int)((microlitres - 1) / FluidBucketCapacity.SafeMaximum + 1));
    }

    /// <summary>Gets the part of <paramref name="contents"/> each of <paramref name="count"/> buckets holds, first bucket first.</summary>
    public static IReadOnlyList<FluidMixture> Split(FluidMixture contents, int count)
    {
        if (contents == null) throw new ArgumentNullException(nameof(contents));
        if (count < 0 || (count == 0) != contents.IsEmpty)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Liquid needs at least one bucket; an empty slot needs none.");
        var parts = new FluidMixture[count];
        var left = contents;
        for (var index = 0; index < count; index++)
        {
            var share = contents.Total / count + (index < contents.Total % count ? 1 : 0);
            parts[index] = index == count - 1 ? left : FluidSplitter.Take(left, share);
            left = left.Minus(parts[index]);
        }

        return parts;
    }

    /// <summary>
    /// Gets what a slot's buckets hold together. The buckets are one container to the player, so the labels are the
    /// first bucket's, and the temperature is only averaged by volume when the buckets differ.
    /// </summary>
    public static FluidMixture Combine(IEnumerable<FluidMixture> buckets)
    {
        if (buckets == null) throw new ArgumentNullException(nameof(buckets));
        var held = FluidMixture.Empty;
        foreach (var bucket in buckets.Where(bucket => !bucket.IsEmpty))
        {
            if (held.IsEmpty)
            {
                held = bucket;
                continue;
            }

            // Averaging equal temperatures can drift by a rounding step, which would read as a change.
            var temperature = held.TemperatureC.Equals(bucket.TemperatureC)
                ? held.TemperatureC
                : FluidTemperature.Mix(held, bucket);
            held = held.Plus(bucket).WithTemperature(temperature);
        }

        return held;
    }
}
