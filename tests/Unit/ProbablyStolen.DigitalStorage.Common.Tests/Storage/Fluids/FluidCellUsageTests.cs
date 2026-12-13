using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidCellUsageTests
{
    [TestCase("1k", 1024L, 9, 56L, 96_800_000L)]
    [TestCase("4k", 4096L, 18, 113L, 398_300_000L)]
    [TestCase("16k", 16384L, 27, 303L, 1_608_100_000L)]
    [TestCase("64k", 65536L, 36, 910L, 6_462_600_000L)]
    [TestCase("256k", 262144L, 45, 2912L, 25_923_200_000L)]
    public void Tier_MatchesTheCapacityTable(string name, long bytes, int slots, long perType, long oneSlotMicrolitres)
    {
        var cell = FluidCellUsage.Of(StorageTier.All.Single(tier => tier.Name == name));

        Assert.That(cell.GetBytes(), Is.EqualTo(bytes));
        Assert.That(cell.GetTotalTypes(), Is.EqualTo(slots));
        Assert.That(cell.GetBytesPerType(), Is.EqualTo(perType));
        Assert.That(cell.FreeMicrolitres(0, 0, true), Is.EqualTo(oneSlotMicrolitres));
        Assert.That(System.Math.Min(oneSlotMicrolitres, FluidBucketCapacity.SafeMaximum) / FluidKeys.Litre,
            Is.EqualTo(name switch { "1k" => 96, "4k" => 398, "16k" => 1608, _ => 2000 }));
        Assert.That(cell.GetKeyType(), Is.SameAs(KeyType.Fluids()));
        Assert.That(FluidCellUsage.FromCellId(cell.CellId), Is.SameAs(cell));
    }

    [Test]
    public void UsedBytes_ChargesTypesAndRoundsVolumeUp()
    {
        var cell = FluidCellUsage.Of(StorageTier.All[0]);

        Assert.That(cell.UsedBytes(0, 0), Is.Zero);
        Assert.That(cell.UsedBytes(1, 1), Is.EqualTo(57));
        Assert.That(cell.UsedBytes(2, 200_000), Is.EqualTo(114));
    }

    [Test]
    public void FreeMicrolitres_CountsThePartlyUsedByteAndTheNewTypeCost()
    {
        var cell = FluidCellUsage.Of(StorageTier.All[0]);

        Assert.That(cell.FreeMicrolitres(1, 1, false), Is.EqualTo((1024 - 57) * 100_000L + 99_999));
        Assert.That(cell.FreeMicrolitres(1, 0, true), Is.EqualTo((1024 - 112) * 100_000L));
        Assert.That(cell.FreeMicrolitres(9, 0, true), Is.Zero);
    }

    [Test]
    public void BucketCapacity_DoublesToTheSafeMaximum()
    {
        Assert.That(FluidBucketCapacity.Initial, Is.EqualTo(50_000_000));
        Assert.That(FluidBucketCapacity.StepFor(50_000_001), Is.EqualTo(100_000_000));
        Assert.That(FluidBucketCapacity.StepFor(1_700_000_000), Is.EqualTo(2_000_000_000));
        Assert.That(FluidBucketCapacity.StepFor(3_000_000_000), Is.EqualTo(2_000_000_000));
        Assert.That(FluidBucketCapacity.SafeMaximum, Is.LessThan(int.MaxValue));
    }

    [TestCase(1L, 1L)]
    [TestCase(999L, 1L)]
    [TestCase(1_000L, 1_000L)]
    [TestCase(999_999L, 1_000L)]
    [TestCase(1_000_000L, 10_000L)]
    public void AmountSteps_FollowTheLabelUnit(long current, long step)
    {
        Assert.That(FluidAmountSteps.StepOf(current), Is.EqualTo(step));
    }
}
