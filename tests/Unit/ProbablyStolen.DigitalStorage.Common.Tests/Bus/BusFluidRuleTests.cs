using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusFluidRuleTests
{
    private static BusFluidFilter Filter(IOBusKind kind, PartitionMode mode, params BusFluidRule[] rules) =>
        new(kind, BusSlotConfig.New(0).With(mode: mode, content: BusSlotContent.Fluids, fluidRules: rules));

    private static readonly BusFluidRule WaterRule = BusFluidRule.FromSample("w", 0, Mix((Water, 5)), 0x0000FF);

    [Test]
    public void Sample_MakesOnePresenceConditionPerLiquid()
    {
        var rule = BusFluidRule.FromSample("r", 3, Mix((Water, 95), (Alcohol, 5)), 0x112233);

        Assert.That(rule.Conditions.All(condition => condition.Operator == PartitionOperator.Contains), Is.True);
        Assert.That(rule.ListedLiquids, Is.EquivalentTo(new[] { Water, Alcohol }));
        Assert.That(rule.Accepts(Mix((Water, 1), (Alcohol, 1))), Is.True);
        Assert.That(rule.Accepts(Mix((Water, 1))), Is.False);
        Assert.Throws<ArgumentException>(new Action(() => rule.WithConditions(Array.Empty<FluidCondition>())));
    }

    [Test]
    public void SampleColor_LastsWhileTheSameLiquidsAreNamed()
    {
        Assert.That(WaterRule.WithConditions(new[] { new FluidCondition(Water, PartitionOperator.Ge, 500_000) }).SampleRgb, Is.EqualTo(0x0000FF));
        Assert.That(WaterRule.WithConditions(new[] { new FluidCondition(Salt, PartitionOperator.Contains) }).SampleRgb, Is.Null);
    }

    [Test]
    public void Import_UsesTheListLikeItemSlotsDo()
    {
        Assert.That(Filter(IOBusKind.Import, PartitionMode.Whitelist).Admits(Mix((Salt, 1)), out _), Is.True);
        Assert.That(Filter(IOBusKind.Import, PartitionMode.Whitelist).Admits(FluidMixture.Empty, out _), Is.False);
        Assert.That(Filter(IOBusKind.Import, PartitionMode.Whitelist, WaterRule).Admits(Mix((Water, 1)), out var matched), Is.True);
        Assert.That(matched, Is.EqualTo(new[] { WaterRule }));
        Assert.That(Filter(IOBusKind.Import, PartitionMode.Whitelist, WaterRule).Admits(Mix((Salt, 1)), out _), Is.False);
        Assert.That(Filter(IOBusKind.Import, PartitionMode.Blacklist, WaterRule).Admits(Mix((Water, 1)), out _), Is.False);
        Assert.That(Filter(IOBusKind.Import, PartitionMode.Blacklist, WaterRule).Admits(Mix((Salt, 1)), out var none), Is.True);
        Assert.That(none, Is.Empty);
        Assert.That(Filter(IOBusKind.Export, PartitionMode.Whitelist).Admits(Mix((Salt, 1)), out _), Is.False);
    }

    [Test]
    public void LoopWarning_NeedsDisjointWhitelistsToGoAway()
    {
        var salt = BusFluidRule.FromSample("s", 0, Mix((Salt, 1)), null);
        bool Loop(BusFluidFilter import, BusFluidFilter export) => BusFluidFilter.MayLoop(import, export);

        Assert.That(Loop(Filter(IOBusKind.Import, PartitionMode.Whitelist), Filter(IOBusKind.Export, PartitionMode.Whitelist, salt)), Is.True);
        Assert.That(Loop(Filter(IOBusKind.Import, PartitionMode.Whitelist, WaterRule), Filter(IOBusKind.Export, PartitionMode.Whitelist, WaterRule)), Is.True);
        Assert.That(Loop(Filter(IOBusKind.Import, PartitionMode.Whitelist, WaterRule), Filter(IOBusKind.Export, PartitionMode.Whitelist, salt)), Is.False);
        Assert.That(Loop(Filter(IOBusKind.Import, PartitionMode.Whitelist), Filter(IOBusKind.Export, PartitionMode.Whitelist)), Is.False);
    }

    [TestCase("1500", FluidVolumeUnit.Millilitre, 1_500_000L, "1500")]
    [TestCase("1.5", FluidVolumeUnit.Litre, 1_500_000L, "1.5")]
    [TestCase(" 0,25 ", FluidVolumeUnit.Millilitre, 250L, "0.25")]
    [TestCase("0,125", FluidVolumeUnit.Litre, 125_000L, "0.125")]
    [TestCase("7", FluidVolumeUnit.Microlitre, 7L, "7")]
    [TestCase("0", FluidVolumeUnit.Litre, 0L, "0")]
    [TestCase("1000000", FluidVolumeUnit.Litre, QuantityLimit.MaxVolume, "1000000")]
    public void Volume_ConvertsExactly(string text, FluidVolumeUnit unit, long microlitres, string formatted)
    {
        Assert.That(FluidVolumeText.TryParse(text, unit, out var limit), Is.True);
        Assert.That(limit.Value, Is.EqualTo(microlitres));
        Assert.That(FluidVolumeText.Format(microlitres, unit), Is.EqualTo(formatted));
    }

    [TestCase("0.5", FluidVolumeUnit.Microlitre)]
    [TestCase("0.0001", FluidVolumeUnit.Millilitre)]
    [TestCase("1000001", FluidVolumeUnit.Litre)]
    [TestCase("-1", FluidVolumeUnit.Litre)]
    [TestCase("1e3", FluidVolumeUnit.Litre)]
    [TestCase("1,000", FluidVolumeUnit.Millilitre)]
    [TestCase("1,000,000", FluidVolumeUnit.Millilitre)]
    [TestCase("", FluidVolumeUnit.Litre)]
    public void Volume_RejectsWhatItCannotStore(string text, FluidVolumeUnit unit) =>
        Assert.That(FluidVolumeText.TryParse(text, unit, out _), Is.False);

    [Test]
    public void Unit_BelongsToOneLimitAndGoesWithIt()
    {
        var node = AdvancedLogisticsNode.ForFluid("r", QuantityLimit.OfVolume(1_500_000), QuantityLimit.OfVolume(7));
        var litres = node.With(QuantityKind.SourceFloor, FluidVolumeUnit.Litre);

        Assert.That((litres.UnitOf(QuantityKind.SourceFloor), litres.Get(QuantityKind.SourceFloor).Value),
            Is.EqualTo(((FluidVolumeUnit?)FluidVolumeUnit.Litre, (long?)1_500_000)));
        Assert.That(litres.UnitOf(QuantityKind.TargetCeiling), Is.EqualTo(FluidVolumeUnit.Millilitre));
        Assert.That(litres, Is.Not.EqualTo(node));
        Assert.That(litres.ForRule("s").UnitOf(QuantityKind.SourceFloor), Is.EqualTo(FluidVolumeUnit.Litre));
        Assert.That(litres.With(QuantityKind.SourceFloor, QuantityLimit.Unset).UnitOf(QuantityKind.SourceFloor), Is.EqualTo(FluidVolumeUnit.Millilitre));
    }
}
