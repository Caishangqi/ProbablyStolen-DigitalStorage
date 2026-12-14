using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class FluidCellInventoryTests
{
    private const long Litre = FluidKeys.Litre;
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly FluidCellUsage Usage = FluidCellUsage.Of(StorageTier.All[0]);
    private static IActionSource Source => ActionSource.OfPlayer("tester");

    [Test]
    public void Insert_EmptyCell_AllocatesBucketAndChargesTypeCost()
    {
        var port = new MemoryFluidBucketPort();
        var cell = Cell(port, WaterRule(0));
        var offered = Mix(20.0, new FluidLabels(90, false, true), (Water, 3 * Litre));

        var result = cell.Insert(offered, long.MaxValue, null, Actionable.Modulate, Source);

        Assert.Multiple(new Action(() =>
        {
            Assert.That(result.Inserted, Is.EqualTo(3 * Litre));
            Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.None));
            Assert.That(result.Slot, Is.EqualTo(new FluidSlotRef(0)));
            Assert.That(port.Allocated, Is.EqualTo(1));
            Assert.That(port.ContentsOf(0).SameAmounts(offered), Is.True);
            Assert.That(port.ContentsOf(0).TemperatureC, Is.EqualTo(20.0));
            Assert.That(port.ContentsOf(0).Labels, Is.EqualTo(new FluidLabels(90, false, true)));
            Assert.That(cell.GetUsedBytes(), Is.EqualTo(Usage.GetBytesPerType() + 30));
            Assert.That(cell.GetStatus(), Is.EqualTo(CellState.NotEmpty));
        }));
    }

    [Test]
    public void Insert_SpareAvailable_BindsSpareBeforeAllocating()
    {
        var port = new MemoryFluidBucketPort { Spares = 1 };
        var cell = Cell(port, WaterRule(0));

        cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That((port.Spares, port.Allocated, port.IsBound(0)), Is.EqualTo((0, 0, true)));
    }

    [Test]
    public void Insert_OccupiedMatchingSlotComesBeforeEarlierEmptyOne()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(1, Mix((Water, Litre)));
        var cell = Cell(port, WaterRule(0), WaterRule(1));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That(result.Slot, Is.EqualTo(new FluidSlotRef(1)));
        Assert.That(port.ContentsOf(1).Total, Is.EqualTo(2 * Litre));
        Assert.That(port.IsBound(0), Is.False);
        Assert.That(cell.IsPreferredStorageFor(Mix((Water, Litre)), Source), Is.True);
    }

    [Test]
    public void Insert_EmptyMatchingSlotsFollowPanelOrder()
    {
        var port = new MemoryFluidBucketPort();
        var cell = Cell(port, AlcoholRule(4), WaterRule(2), WaterRule(3));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That(result.Slot, Is.EqualTo(new FluidSlotRef(2)));
        Assert.That(cell.IsPreferredStorageFor(Mix((Water, Litre)), Source), Is.True);
    }

    [Test]
    public void Insert_NoRuleAccepts_ReportsMismatchAndChangesNothing()
    {
        var port = new MemoryFluidBucketPort();
        var cell = Cell(port, WaterRule(0));

        var result = cell.Insert(Mix((Water, Litre), (Alcohol, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That((result.Inserted, result.Reason), Is.EqualTo((0L, FluidStoreReason.Mismatch)));
        Assert.That(port.IsBound(0), Is.False);
    }

    [Test]
    public void Insert_Target_UsesOnlyThatSlot()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(1, Mix((Water, Litre)));
        var cell = Cell(port, WaterRule(0), WaterRule(1));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, new FluidSlotRef(0), Actionable.Modulate, Source);

        Assert.That(result.Slot, Is.EqualTo(new FluidSlotRef(0)));
        Assert.That((port.ContentsOf(0).Total, port.ContentsOf(1).Total), Is.EqualTo((Litre, Litre)));
    }

    [Test]
    public void Insert_TargetWithOtherRule_ReportsMismatch()
    {
        var cell = Cell(new MemoryFluidBucketPort(), AlcoholRule(0), WaterRule(1));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, new FluidSlotRef(0), Actionable.Modulate, Source);

        Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.Mismatch));
    }

    [Test]
    public void Insert_UnknownTarget_ReportsUnknownSlot()
    {
        var cell = Cell(new MemoryFluidBucketPort(), WaterRule(0));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, new FluidSlotRef(7), Actionable.Modulate, Source);

        Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.UnknownSlot));
    }

    [Test]
    public void Insert_MaxAmount_SplitsInProportion()
    {
        var port = new MemoryFluidBucketPort();
        var cell = Cell(port, MixRule(0));

        var result = cell.Insert(Mix((Water, 3 * Litre), (Alcohol, Litre)), 2 * Litre, null, Actionable.Modulate, Source);

        Assert.That(result.Moved.Get(Water), Is.EqualTo(3 * Litre / 2));
        Assert.That(result.Moved.Get(Alcohol), Is.EqualTo(Litre / 2));
        Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.None));
        Assert.That(port.ContentsOf(0).SameAmounts(result.Moved), Is.True);
    }

    [Test]
    public void Insert_CellBytesRunOut_PartialWithoutSpillingIntoOtherSlot()
    {
        var port = new MemoryFluidBucketPort();
        // 56 bytes of type cost leave 968 bytes, so 96.8 L fit in total.
        port.Fill(0, Mix((Water, 90 * Litre)), 100 * Litre);
        var cell = Cell(port, WaterRule(0), WaterRule(1));

        var result = cell.Insert(Mix((Water, 10 * Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That(result.Inserted, Is.EqualTo(68 * Litre / 10));
        Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.Capacity));
        Assert.That(port.IsBound(1), Is.False);
        Assert.That(cell.GetStatus(), Is.EqualTo(CellState.Full));
    }

    [Test]
    public void Insert_NewSlotWithoutRoomForTypeCost_ReportsTypeLimit()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, 96 * Litre)), 100 * Litre);
        var cell = Cell(port, WaterRule(0), AlcoholRule(1));

        var result = cell.Insert(Mix((Alcohol, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That((result.Inserted, result.Reason), Is.EqualTo((0L, FluidStoreReason.TypeLimit)));
        Assert.That(cell.GetStatus(), Is.EqualTo(CellState.TypesFull));
    }

    [Test]
    public void Insert_GrowsBucketPastInitialCapacity()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, 45 * Litre)));
        var cell = Cell(port, WaterRule(0));

        var result = cell.Insert(Mix((Water, 10 * Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That(result.Inserted, Is.EqualTo(10 * Litre));
        Assert.That(port.CapacityOf(0), Is.EqualTo(100 * Litre));
    }

    [Test]
    public void Insert_GrowFails_KeepsBucketAndFillsWhatFits()
    {
        var port = new MemoryFluidBucketPort { RefuseGrow = true };
        port.Fill(0, Mix((Water, 45 * Litre)));
        var cell = Cell(port, WaterRule(0), WaterRule(1));

        var result = cell.Insert(Mix((Water, 10 * Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That((result.Inserted, result.Reason), Is.EqualTo((5 * Litre, FluidStoreReason.BucketFull)));
        Assert.That((port.ContentsOf(0).Total, port.CapacityOf(0)), Is.EqualTo((50 * Litre, 50 * Litre)));
        Assert.That(port.IsBound(1), Is.False);
    }

    [Test]
    public void Insert_Simulate_ChangesNothing()
    {
        var port = new MemoryFluidBucketPort();
        var cell = Cell(port, WaterRule(0));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Simulate, Source);

        Assert.That(result.Inserted, Is.EqualTo(Litre));
        Assert.That((port.IsBound(0), port.Allocated), Is.EqualTo((false, 0)));
    }

    [Test]
    public void ExtractOnly_RefusesInsertButReleasesLiquid()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var cell = Cell(port, CellWriteState.ExtractOnly, WaterRule(0));

        var insert = cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);
        var extract = cell.Extract(new FluidSlotRef(0), Litre, Actionable.Modulate, Source);

        Assert.That(insert.Reason, Is.EqualTo(FluidStoreReason.ReadOnly));
        Assert.That(extract.Extracted, Is.EqualTo(Litre));
        Assert.That(cell.IsPreferredStorageFor(Mix((Water, Litre)), Source), Is.False);
    }

    [Test]
    public void Insert_FirstWriteRefused_ReturnsBucketAndReportsRefused()
    {
        var port = new MemoryFluidBucketPort { Spares = 1, RefuseWrites = true };
        var cell = Cell(port, WaterRule(0));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That((result.Inserted, result.Reason), Is.EqualTo((0L, FluidStoreReason.Refused)));
        Assert.That((port.IsBound(0), port.Spares), Is.EqualTo((false, 1)));
    }

    [Test]
    public void Insert_WriteNotConfirmed_ReportsUncertain()
    {
        var port = new MemoryFluidBucketPort { MisreportWrites = true };
        port.Fill(0, Mix((Water, Litre)));
        var cell = Cell(port, WaterRule(0));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That((result.Inserted, result.Reason), Is.EqualTo((0L, FluidStoreReason.Uncertain)));
    }

    [Test]
    public void Insert_AllocateRefused_ReportsRefused()
    {
        var port = new MemoryFluidBucketPort { RefuseAllocate = true };
        var cell = Cell(port, WaterRule(0));

        var result = cell.Insert(Mix((Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.Refused));
    }

    [Test]
    public void Insert_IntoHeldLiquid_MixesTemperatureAndClearsStripTest()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix(30.0, new FluidLabels(80, false, true), (Water, Litre)));
        var cell = Cell(port, WaterRule(0));

        cell.Insert(Mix(10.0, new FluidLabels(95, true, true), (Water, Litre)), long.MaxValue, null, Actionable.Modulate, Source);

        Assert.That(port.ContentsOf(0).TemperatureC, Is.EqualTo(20.0));
        Assert.That(port.ContentsOf(0).Labels, Is.EqualTo(new FluidLabels(80, false, false)));
    }

    [Test]
    public void Extract_Partial_KeepsProportionsAndBucket()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, 3 * Litre), (Alcohol, Litre)));
        var cell = Cell(port, MixRule(0));

        var result = cell.Extract(new FluidSlotRef(0), 2 * Litre, Actionable.Modulate, Source);

        Assert.That((result.Moved.Get(Water), result.Moved.Get(Alcohol)), Is.EqualTo((3 * Litre / 2, Litre / 2)));
        Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.None));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(2 * Litre));
        Assert.That(port.IsBound(0), Is.True);
    }

    [Test]
    public void Extract_All_ReleasesBucketAndTypeCost()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var cell = Cell(port, WaterRule(0));

        var result = cell.Extract(new FluidSlotRef(0), 5 * Litre, Actionable.Modulate, Source);

        Assert.That((result.Extracted, result.Reason), Is.EqualTo((Litre, FluidStoreReason.Empty)));
        Assert.That((port.IsBound(0), port.Released, port.Spares), Is.EqualTo((false, 1, 1)));
        Assert.That(cell.GetUsedBytes(), Is.Zero);
        Assert.That(cell.GetStatus(), Is.EqualTo(CellState.Empty));
    }

    [Test]
    public void Extract_ReleaseRefused_LeavesEmptyBucketBoundWithoutTypeCost()
    {
        var port = new MemoryFluidBucketPort { RefuseRelease = true };
        port.Fill(0, Mix((Water, Litre)));
        var cell = Cell(port, WaterRule(0));

        var result = cell.Extract(new FluidSlotRef(0), Litre, Actionable.Modulate, Source);

        Assert.That((result.Extracted, result.Reason), Is.EqualTo((Litre, FluidStoreReason.None)));
        Assert.That(port.IsBound(0), Is.True);
        Assert.That(port.ContentsOf(0).IsEmpty, Is.True);
    }

    [Test]
    public void Extract_EmptyOrUnknownSlot_MovesNothing()
    {
        var cell = Cell(new MemoryFluidBucketPort(), WaterRule(0));

        Assert.That(cell.Extract(new FluidSlotRef(0), Litre, Actionable.Modulate, Source).Reason,
            Is.EqualTo(FluidStoreReason.Empty));
        Assert.That(cell.Extract(new FluidSlotRef(3), Litre, Actionable.Modulate, Source).Reason,
            Is.EqualTo(FluidStoreReason.UnknownSlot));
    }

    [Test]
    public void Extract_Simulate_ChangesNothing()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var cell = Cell(port, WaterRule(0));

        var result = cell.Extract(new FluidSlotRef(0), Litre, Actionable.Simulate, Source);

        Assert.That(result.Extracted, Is.EqualTo(Litre));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Extract_WriteNotConfirmed_ReportsUncertain()
    {
        var port = new MemoryFluidBucketPort { MisreportWrites = true };
        port.Fill(0, Mix((Water, Litre)));
        var cell = Cell(port, WaterRule(0));

        var result = cell.Extract(new FluidSlotRef(0), Litre, Actionable.Modulate, Source);

        Assert.That((result.Extracted, result.Reason), Is.EqualTo((0L, FluidStoreReason.Uncertain)));
    }

    [Test]
    public void InsertThenExtract_ConservesEveryComponent()
    {
        var port = new MemoryFluidBucketPort();
        var cell = Cell(port, MixRule(0));
        var offered = Mix((Water, 7_777_777), (Alcohol, 3_333_333));

        var inserted = cell.Insert(offered, 5_000_001, null, Actionable.Modulate, Source).Moved;
        var first = cell.Extract(new FluidSlotRef(0), 1_234_567, Actionable.Modulate, Source).Moved;
        var rest = cell.Extract(new FluidSlotRef(0), long.MaxValue, Actionable.Modulate, Source).Moved;

        Assert.That(first.Plus(rest).SameAmounts(inserted), Is.True);
        Assert.That(port.IsBound(0), Is.False);
    }

    [Test]
    public void GetAvailableBuckets_ListsFilledSlotsInPanelOrder()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(2, Mix((Water, Litre)));
        port.Fill(1, Mix((Alcohol, 2 * Litre)));
        var cell = Cell(port, WaterRule(2), WaterRule(0), AlcoholRule(1));
        var buckets = new List<FluidBucketView>();

        cell.GetAvailableBuckets(buckets);

        Assert.That(buckets.Select(bucket => (bucket.Slot.SlotId, bucket.Contents.Total)),
            Is.EqualTo(new[] { (2, Litre), (1, 2 * Litre) }));
        Assert.That(cell.GetKeyType(), Is.SameAs(KeyType.Fluids()));
    }

    [Test]
    public void EqualDistribution_CapsSimulationAndCommitAtConfiguredSharesAndNeverBlocksExtraction()
    {
        var port = new MemoryFluidBucketPort();
        var partition = FluidPartitionConfig.Of(17, new[] { (1, MixRule(0)), (15, WaterRule(1)) }, 2);
        var upgrades = UpgradeInventory.Empty.With(InstalledModule.EqualDistribution());
        var cell = new FluidCellInventory(Usage, partition, port, CellWriteState.Writable, upgrades);
        var offer = Mix((Water, 40 * Litre), (Alcohol, 20 * Litre));
        var slot = new FluidSlotRef(0);
        // Floor(512 / 17) costs 30 bytes per filled bucket. Two configured shares get 48.2 L each.
        var preview = cell.Insert(offer, offer.Total, slot, Actionable.Simulate, Source);
        Assert.That((preview.Inserted, preview.Reason), Is.EqualTo((48_200_000L, FluidStoreReason.DistributionQuota)));
        Assert.That(port.IsBound(0), Is.False);
        var commit = cell.Insert(offer, offer.Total, slot, Actionable.Modulate, Source);
        Assert.That(commit.Moved.SameAmounts(preview.Moved), Is.True);
        Assert.That(offer.Minus(commit.Moved).Plus(port.ContentsOf(0)).SameAmounts(offer), Is.True);
        port.Fill(0, offer, 100 * Litre);
        Assert.That(cell.Insert(offer, Litre, slot, Actionable.Modulate, Source).Reason, Is.EqualTo(FluidStoreReason.DistributionQuota));
        Assert.That(cell.Extract(slot, offer.Total, Actionable.Modulate, Source).Moved.SameAmounts(offer), Is.True);
    }

    private static FluidCellInventory Cell(MemoryFluidBucketPort port, params FluidRuleSlot[] slots) =>
        Cell(port, CellWriteState.Writable, slots);

    private static FluidCellInventory Cell(MemoryFluidBucketPort port, CellWriteState state, params FluidRuleSlot[] slots) =>
        new(Usage, FluidPartitionConfig.Of(Usage.RuleSlots, slots.Select((slot, index) => (index, slot)), slots.Max(slot => slot.SlotId) + 1), port, state);

    private static FluidRuleSlot WaterRule(int id) => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "water");

    private static FluidRuleSlot AlcoholRule(int id) => FluidRuleSlot.FromSample(id, Mix((Alcohol, 1)), "alcohol");

    private static FluidRuleSlot MixRule(int id) => FluidRuleSlot.FromSample(id, Mix((Water, 1), (Alcohol, 1)), "mix");

    private static FluidMixture Mix(params (FluidKey Key, long Amount)[] parts) =>
        Mix(FluidMixture.EmptyTemperature, FluidLabels.None, parts);

    private static FluidMixture Mix(double temperature, FluidLabels labels, params (FluidKey Key, long Amount)[] parts) =>
        FluidMixture.Of(parts.Select(part => new KeyValuePair<FluidKey, long>(part.Key, part.Amount)), temperature, labels);
}
