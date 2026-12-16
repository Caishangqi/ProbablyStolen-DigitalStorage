using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Sizes of an internal bucket. A new bucket holds 50 L and grows in place by doubling to 2,000 L, which leaves margin
/// below the game's 32-bit microlitre capacity (about 2,147 L). A slot that holds more uses more buckets.
/// </summary>
public static class FluidBucketCapacity
{
    /// <summary>The capacity of a new bucket, in microlitres.</summary>
    public const long Initial = 50 * FluidKeys.Litre;

    /// <summary>The largest capacity a bucket reaches, in microlitres.</summary>
    public const long SafeMaximum = 2_000 * FluidKeys.Litre;

    /// <summary>Gets the capacity steps in microlitres, smallest first.</summary>
    public static IReadOnlyList<long> Steps { get; } = new[]
    {
        50 * FluidKeys.Litre, 100 * FluidKeys.Litre, 200 * FluidKeys.Litre, 400 * FluidKeys.Litre,
        800 * FluidKeys.Litre, 1_600 * FluidKeys.Litre, SafeMaximum,
    };

    /// <summary>Gets the smallest step that holds <paramref name="microlitres"/>, capped at <see cref="SafeMaximum"/>.</summary>
    public static long StepFor(long microlitres)
    {
        if (microlitres < 0) throw new ArgumentOutOfRangeException(nameof(microlitres));
        foreach (var step in Steps)
            if (step >= microlitres) return step;
        return SafeMaximum;
    }

    /// <summary>Gets whether <paramref name="capacity"/> is a valid bucket capacity.</summary>
    public static bool IsValid(long capacity) => capacity > 0 && capacity <= SafeMaximum;
}
