using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidTemperatureTests
{
    [Test]
    public void Mix_WeightsByVolume()
    {
        Assert.That(FluidTemperature.Mix(3, 20, 1, 60), Is.EqualTo(30).Within(1e-9));
    }

    [Test]
    public void Mix_EmptyReceiverTakesTheIncomingTemperature()
    {
        Assert.That(FluidTemperature.Mix(0, 24, 5, 80), Is.EqualTo(80));
        Assert.That(FluidTemperature.Mix(FluidMixture.Empty, Mix((Water, 5)).WithTemperature(70)), Is.EqualTo(70));
    }

    [Test]
    public void Mix_NothingAtAllIsZeroAsInTheGame()
    {
        Assert.That(FluidTemperature.Mix(0, 24, 0, 80), Is.Zero);
    }
}
