using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidPartitionCodecTests
{
    private static FluidPartitionConfig TwoSlots()
    {
        var config = FluidPartitionConfig.Empty(9);
        config.TryAdd(0, id => FluidRuleSlot.FromSample(id, Mix((Water, 95), (Alcohol, 5)), "Wine | 1\tx"), out config, out _);
        config.TryAdd(4, id => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "Water").WithNames("Water", "Tap")
            .WithAutoName(false, 1).WithColor(FluidColorMode.Custom, 0x102030)
            .WithRecipe(new[] { Water }, new[] { new FluidCondition(Water, FluidConditionKind.Above, 999_000) }),
            out config, out _);
        return config;
    }

    [Test]
    public void Format_RoundTripsEverySetting()
    {
        var config = TwoSlots();

        Assert.That(FluidPartitionCodec.TryParse(FluidPartitionCodec.Format(config), 9, out var parsed), Is.True);
        Assert.That(parsed!.NextSlotId, Is.EqualTo(2));
        Assert.That(parsed.Positions, Is.EqualTo(new[] { 0, 4 }));
        Assert.That(parsed.Slots.Select(slot => slot.PartitionName), Is.EqualTo(new[] { "Wine | 1\tx", "Water" }));
        var water = parsed.Slots[1];
        Assert.That(water.TerminalName, Is.EqualTo("Tap"));
        Assert.That(water.AutoNameEnabled, Is.False);
        Assert.That(water.CustomRgb, Is.EqualTo(0x102030));
        Assert.That(water.BaseRecipe, Is.EqualTo(config.Slots[1].BaseRecipe));
        Assert.That(water.Conditions, Is.EqualTo(config.Slots[1].Conditions));
        Assert.That(FluidPartitionCodec.Format(parsed), Is.EqualTo(FluidPartitionCodec.Format(config)));
    }

    [TestCase("")]
    [TestCase("next=x")]
    [TestCase("next=01")]
    [TestCase("next=1\n0\t0\twater\t\tA\t\t1\t1\tauto\textra")]
    [TestCase("next=1\n0\t0\t\t\tA\t\t1\t1\tauto")]
    [TestCase("next=1\n0\t0\twater\twater:z:0\tA\t\t1\t1\tauto")]
    [TestCase("next=1\n0\t0\twater\t\tA\t\t1\t1\tFFFFFF")]
    [TestCase("next=1\n1\t0\twater\t\tA\t\t1\t1\tauto")]
    [TestCase("next=2\n0\t0\twater\t\tA\t\t1\t1\tauto\n0\t1\twater\t\tB\t\t1\t1\tauto")]
    [TestCase("next=1\n0\t0\twater,water\t\tA\t\t1\t1\tauto")]
    [TestCase("next=1\n0\t0\twater\t\tA%2\t\t1\t1\tauto")]
    [TestCase("next=1\n0\twater\t\tA\t\t1\t1\tauto")]
    [TestCase("next=1\n0\t9\twater\t\tA\t\t1\t1\tauto")]
    [TestCase("next=1\n0\t-1\twater\t\tA\t\t1\t1\tauto")]
    [TestCase("next=2\n0\t3\twater\t\tA\t\t1\t1\tauto\n1\t3\twater\t\tB\t\t1\t1\tauto")]
    public void TryParse_RefusesDamagedText(string text)
    {
        Assert.That(FluidPartitionCodec.TryParse(text, 9, out var config), Is.False);
        Assert.That(config, Is.Null);
    }

    [Test]
    public void TryParse_RefusesMoreSlotsThanTheTierOffers()
    {
        Assert.That(FluidPartitionCodec.TryParse(FluidPartitionCodec.Format(TwoSlots()), 1, out _), Is.False);
        Assert.That(FluidPartitionCodec.TryParse(new string('x', FluidPartitionCodec.MaxTextLength + 1), 9, out _), Is.False);
    }

    [Test]
    public void TryFormat_RoundTripsTheMaximumRulesAndPreservesPositionsAndIds()
    {
        var limit = FluidPartitionCodec.MaxSlotLines;
        var config = FluidPartitionConfig.Of(limit, Enumerable.Range(0, limit).Select(position =>
            (position, new FluidRuleSlot(position + 4, new[] { Water }, Array.Empty<FluidCondition>(), "W", autoNameMax: 1))), limit + 4);
        Assert.That(FluidPartitionCodec.TryFormat(config, out var text), Is.True);
        Assert.That(FluidPartitionCodec.TryParse(text, limit, out var read), Is.True);
        Assert.That(read!.Positions, Is.EqualTo(config.Positions));
        Assert.That(read.Slots.Select(slot => slot.SlotId), Is.EqualTo(config.Slots.Select(slot => slot.SlotId)));
        Assert.That(read.NextSlotId, Is.EqualTo(config.NextSlotId));
        Assert.That(FluidPartitionCodec.TryParse(text, 45, out _), Is.False);
    }

    [Test]
    public void TryFormat_RefusesOverlongTextAndOutOfRangePositions()
    {
        var slot = FluidRuleSlot.FromSample(0, Mix((Water, 1)), "Water");
        var limit = FluidPartitionCodec.MaxSlotLines;
        var outside = FluidPartitionConfig.Of(limit + 1, new[] { (limit, slot) }, 1);
        Assert.That(FluidPartitionCodec.TryFormat(outside, out var outsideText), Is.False);
        Assert.That(outsideText, Is.Null);
        var large = FluidPartitionConfig.Of(limit, Enumerable.Range(0, 200).Select(position =>
            (position, FluidRuleSlot.FromSample(position, Mix((Water, 1)), new string('液', 64)))), 200);
        Assert.That(FluidPartitionCodec.TryFormat(large, out var largeText), Is.False);
        Assert.That(largeText, Is.Null);
    }

    [Test]
    public void TryReplace_ChangesAnyRuleButOnlyAnEmptySlotIsRemoved()
    {
        var config = TwoSlots();
        var wine = config.Slots[0];

        Assert.That(config.TryReplace(wine.WithNames("Red", null), out var renamed), Is.EqualTo(FluidPartitionEdit.Done));
        Assert.That(renamed.Slots[0].PartitionName, Is.EqualTo("Red"));
        Assert.That(config.TryReplace(wine.WithRecipe(wine.BaseRecipe, Array.Empty<FluidCondition>()), out var loosened),
            Is.EqualTo(FluidPartitionEdit.Done));
        Assert.That(loosened.Slots[0].Conditions, Is.Empty);
        Assert.That(config.TryRemove(wine.SlotId, _ => true, out _), Is.EqualTo(FluidPartitionEdit.HoldsLiquid));
        Assert.That(config.TryRemove(wine.SlotId, _ => false, out var removed), Is.EqualTo(FluidPartitionEdit.Done));
        Assert.That(removed.Slots.Single().SlotId, Is.EqualTo(1));
        Assert.That(removed.Positions.Single(), Is.EqualTo(4));
        Assert.That(removed.NextSlotId, Is.EqualTo(2));
    }

    [Test]
    public void TryMove_SwapsCellsAndKeepsGridOrder()
    {
        var config = TwoSlots();

        Assert.That(config.TryMove(0, 6, out var moved), Is.EqualTo(FluidPartitionEdit.Done));
        Assert.That(moved.Slots.Select(slot => slot.SlotId), Is.EqualTo(new[] { 1, 0 }));
        Assert.That(moved.Positions, Is.EqualTo(new[] { 4, 6 }));
        Assert.That(moved.TryMove(1, 6, out var swapped), Is.EqualTo(FluidPartitionEdit.Done));
        Assert.That(swapped.PositionOf(1), Is.EqualTo(6));
        Assert.That(swapped.PositionOf(0), Is.EqualTo(4));
        Assert.That(swapped.Slots.Select(slot => slot.SlotId), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(config.TryMove(0, 9, out _), Is.EqualTo(FluidPartitionEdit.OutsideGrid));
        Assert.That(config.TryMove(7, 1, out _), Is.EqualTo(FluidPartitionEdit.UnknownSlot));
    }

    [Test]
    public void Of_OrdersSlotsByGridCell()
    {
        var late = FluidRuleSlot.FromSample(0, Mix((Water, 1)), "Late");
        var early = FluidRuleSlot.FromSample(1, Mix((Water, 1)), "Early");

        var config = FluidPartitionConfig.Of(9, new[] { (5, late), (1, early) }, 2);

        Assert.That(config.Slots.Select(slot => slot.PartitionName), Is.EqualTo(new[] { "Early", "Late" }));
        Assert.That(config.Positions, Is.EqualTo(new[] { 1, 5 }));
        Assert.That(config.At(3), Is.Null);
    }

    [Test]
    public void TryAdd_RefusesATakenOrOutsideCell()
    {
        var config = TwoSlots();

        Assert.That(config.TryAdd(4, id => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "B"), out _, out _), Is.False);
        Assert.That(config.TryAdd(9, id => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "B"), out _, out _), Is.False);
        Assert.That(config.TryAdd(2, id => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "B"), out var added, out _), Is.True);
        Assert.That(added.Positions, Is.EqualTo(new[] { 0, 2, 4 }));
        Assert.That(added.At(2)!.SlotId, Is.EqualTo(2));
    }

    [Test]
    public void TryAdd_StopsAtCapacityAndNeverReusesIds()
    {
        var config = FluidPartitionConfig.Empty(1);
        Assert.That(config.TryAdd(0, id => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "A"), out config, out _), Is.True);
        Assert.That(config.TryAdd(0, id => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "B"), out _, out _), Is.False);
        config.TryRemove(0, _ => false, out config);
        config.TryAdd(0, id => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "C"), out config, out var added);
        Assert.That(added!.SlotId, Is.EqualTo(1));
    }

    [Test]
    public void Binding_RoundTripsAndRefusesDuplicates()
    {
        var binding = FluidBucketBinding.None.Bind(4, 1).Bind(1, 2).Release(1, out _).Bind(0, 3);

        Assert.That(binding.Format(), Is.EqualTo("0:3;4:1|2"));
        Assert.That(FluidBucketBinding.TryParse(binding.Format(), out var parsed), Is.True);
        Assert.That(parsed, Is.EqualTo(binding));
        Assert.That(FluidBucketBinding.TryParse("0:1;1:1|", out _), Is.False);
        Assert.That(FluidBucketBinding.TryParse("0:1|1", out _), Is.False);
        Assert.That(FluidBucketBinding.TryParse("0:0|", out _), Is.False);
        Assert.That(FluidBucketBinding.TryParse("0:1", out _), Is.False);
        Assert.That(FluidBucketBinding.TryParse("|", out var none), Is.True);
        Assert.That(none, Is.EqualTo(FluidBucketBinding.None));
    }

    [Test]
    public void Binding_ReleaseKeepsOneSpare()
    {
        var binding = FluidBucketBinding.None.Bind(0, 1).Bind(1, 2);

        binding = binding.Release(0, out var firstFreed);
        Assert.That(firstFreed, Is.Null);
        Assert.That(binding.SparePage, Is.EqualTo(1));
        binding = binding.Release(1, out var secondFreed);
        Assert.That(secondFreed, Is.EqualTo(2));
        Assert.That(binding.AfterPageRemoved(2).SparePage, Is.EqualTo(1));
    }
}
