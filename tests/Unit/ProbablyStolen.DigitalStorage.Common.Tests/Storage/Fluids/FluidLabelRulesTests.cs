using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidLabelRulesTests
{
    private static readonly FluidLabels Source = new(9900, false, true);
    private static readonly FluidLabels Bucket = new(9000, true, true);

    [Test]
    public void OnReceive_EmptyBucket_TakesTheSourceLabels()
    {
        Assert.That(FluidLabelRules.OnReceive(FluidLabels.None, true, Source), Is.EqualTo(Source));
    }

    [Test]
    public void OnReceive_FilledBucket_KeepsItsClaimAndLosesTheStripTest()
    {
        Assert.That(FluidLabelRules.OnReceive(Bucket, false, Source), Is.EqualTo(new FluidLabels(9000, true, false)));
    }

    [Test]
    public void OnPouredOut_ClearsLabelsOnlyWhenEmpty()
    {
        Assert.That(FluidLabelRules.OnPouredOut(Bucket, true), Is.EqualTo(FluidLabels.None));
        Assert.That(FluidLabelRules.OnPouredOut(Bucket, false), Is.EqualTo(Bucket));
        Assert.That(FluidLabelRules.OnEmptied(), Is.EqualTo(FluidLabels.None));
    }
}
