using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidDisplayRulesTests
{
    [Test]
    public void Dilution_WarnsAboveFivePointsOnly()
    {
        var bucket = Mix((Water, 900), (Alcohol, 100));

        Assert.That(FluidDilution.Warnings(bucket, Mix((Water, 950), (Alcohol, 50))), Is.Empty);
        var warnings = FluidDilution.Warnings(bucket, Mix((Water, 951), (Alcohol, 49)));
        Assert.That(warnings.Select(warning => warning.Key), Is.EquivalentTo(new[] { Water, Alcohol }));
        Assert.That(warnings.Single(warning => warning.Key == Alcohol).BeforePartsPerMillion, Is.EqualTo(100_000));
        Assert.That(warnings.Single(warning => warning.Key == Alcohol).AfterPartsPerMillion, Is.EqualTo(74_500));
    }

    [Test]
    public void Dilution_EmptyBucketNeverWarns()
    {
        Assert.That(FluidDilution.Warnings(FluidMixture.Empty, Mix((Water, 1))), Is.Empty);
    }

    [Test]
    public void Naming_ListsLargestFirstAndBreaksTiesByLiquid()
    {
        var bucket = Mix((Water, 5), (Mineral, 2), (Alcohol, 2), (Salt, 1));

        Assert.That(FluidNaming.Leading(bucket, 3), Is.EqualTo(new[] { Water, Alcohol, Mineral }));
        Assert.That(FluidNaming.Leading(Mix((Water, 1)), 3), Is.EqualTo(new[] { Water }));
        Assert.That(FluidNaming.DefaultPartitionComponent(bucket), Is.EqualTo(Water));
    }

    [Test]
    public void Naming_ManualNameWhenEmptyOrDisabled()
    {
        var slot = FluidRuleSlot.FromSample(0, Mix((Water, 1), (Salt, 1)), "Brine");

        Assert.That(FluidNaming.TerminalNameComponents(slot, FluidMixture.Empty), Is.Empty);
        Assert.That(FluidNaming.TerminalNameComponents(slot.WithAutoName(false, 1), Mix((Water, 1), (Salt, 1))), Is.Empty);
        Assert.That(FluidNaming.TerminalNameComponents(slot, Mix((Water, 1), (Salt, 1))), Has.Count.EqualTo(2));
        Assert.That(slot.WithNames("Brine", "Sea").ManualName, Is.EqualTo("Sea"));
    }

    [Test]
    public void Color_WeightsByAmountAndStrength()
    {
        var color = FluidColor.Mix(new[]
        {
            new FluidColorPart(1, 0xFF0000, 1),
            new FluidColorPart(1, 0x0000FF, 3),
        });

        Assert.That(color, Is.EqualTo(0x4000BF));
    }

    [Test]
    public void Color_SkipsMissingColorsAndKeepsRealBlack()
    {
        Assert.That(FluidColor.Mix(new[] { new FluidColorPart(5, null, 1), new FluidColorPart(1, 0x00FF00, 1) }), Is.EqualTo(0x00FF00));
        Assert.That(FluidColor.Mix(new[] { new FluidColorPart(5, null, 1) }), Is.EqualTo(FluidColor.NeutralRgb));
        Assert.That(FluidColor.Mix(new[] { new FluidColorPart(5, 0x000000, 1) }), Is.Zero);
    }

    [Test]
    public void Color_CustomOverridesUntilSetBackToAuto()
    {
        var slot = FluidRuleSlot.FromSample(0, Mix((Water, 1)), "A").WithColor(FluidColorMode.Custom, 0x123456);
        var parts = new[] { new FluidColorPart(1, 0xFFFFFF, 1) };

        Assert.That(FluidColor.Resolve(slot, parts), Is.EqualTo(0x123456));
        Assert.That(FluidColor.Resolve(slot.WithColor(FluidColorMode.Auto, null), parts), Is.EqualTo(0xFFFFFF));
    }
}
