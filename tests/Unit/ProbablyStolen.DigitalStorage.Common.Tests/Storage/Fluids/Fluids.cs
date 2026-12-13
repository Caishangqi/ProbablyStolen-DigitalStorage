using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

internal static class Fluids
{
    internal static readonly FluidKey Water = FluidKey.Of("water");
    internal static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    internal static readonly FluidKey Mineral = FluidKey.Of("mineral");
    internal static readonly FluidKey Salt = FluidKey.Of("salt");

    internal static FluidMixture Mix(params (FluidKey Key, long Amount)[] parts) =>
        FluidMixture.Of(parts.Select(part => new KeyValuePair<FluidKey, long>(part.Key, part.Amount)));

    internal static FluidMixture Liquids(int count, long each) =>
        FluidMixture.Of(Enumerable.Range(0, count).Select(index => new KeyValuePair<FluidKey, long>(FluidKey.Of("liquid_" + index), each)));
}
