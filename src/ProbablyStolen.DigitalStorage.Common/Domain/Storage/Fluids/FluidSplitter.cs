using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Splits an amount off a mixture in proportion to its liquids with the largest-remainder method the game uses when
/// pouring: each liquid first gets its whole share, then the leftover microlitres go one each to the largest
/// remainders, ties broken by the larger amount and then by liquid order. A trace liquid whose share rounds to zero
/// stays in the source.
/// </summary>
public static class FluidSplitter
{
    /// <summary>
    /// Gets the part of <paramref name="source"/> that <paramref name="amount"/> microlitres take, with the source's
    /// temperature and labels. Asking for the whole or more takes everything.
    /// </summary>
    public static FluidMixture Take(FluidMixture source, long amount)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount cannot be negative.");
        if (amount == 0 || source.IsEmpty) return FluidMixture.Empty.WithTemperature(source.TemperatureC).WithLabels(source.Labels);
        if (amount >= source.Total) return source;

        var parts = source.Components.ToArray();
        var taken = new long[parts.Length];
        var remainders = new decimal[parts.Length];
        long given = 0;
        for (var index = 0; index < parts.Length; index++)
        {
            // decimal keeps the product exact: both factors can approach the 2,000 L bucket limit.
            var product = (decimal)parts[index].Value * amount;
            taken[index] = (long)decimal.Floor(product / source.Total);
            remainders[index] = product - (decimal)taken[index] * source.Total;
            given += taken[index];
        }

        var leftover = amount - given;
        var order = Enumerable.Range(0, parts.Length)
            .Where(index => remainders[index] > 0)
            .OrderByDescending(index => remainders[index])
            .ThenByDescending(index => parts[index].Value)
            .ThenBy(index => index);
        foreach (var index in order)
        {
            if (leftover == 0) break;
            taken[index]++;
            leftover--;
        }

        return FluidMixture.Of(parts.Select((part, index) => new KeyValuePair<FluidKey, long>(part.Key, taken[index])),
            source.TemperatureC, source.Labels);
    }
}
