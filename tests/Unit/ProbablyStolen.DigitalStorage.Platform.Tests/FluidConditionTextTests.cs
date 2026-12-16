using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
public sealed class FluidConditionTextTests
{
    [TestCase("20", 200_000)]
    [TestCase(" 20 % ", 200_000)]
    [TestCase("0.5%", 5_000)]
    [TestCase("100", 1_000_000)]
    [TestCase("0", 0)]
    public void TryPartsPerMillion_ReadsAPercentage(string typed, int expected)
    {
        Assert.That(FluidConditionText.TryPartsPerMillion(typed, out var ppm), Is.True);
        Assert.That(ppm, Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("1,5")]
    [TestCase("1,000")]
    [TestCase("-1")]
    [TestCase("100.1")]
    [TestCase("1e1")]
    [TestCase("abc")]
    public void TryPartsPerMillion_RefusesAnythingElse(string? typed)
    {
        Assert.That(FluidConditionText.TryPartsPerMillion(typed, out var ppm), Is.False);
        Assert.That(ppm, Is.Zero);
    }
}
