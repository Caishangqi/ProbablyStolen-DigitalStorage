using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Bus;

/// <summary>Editing fluid slots: links, samples, the rule page, limits and what the overview shows.</summary>
[TestFixture]
public sealed class BusFluidDraftTests
{
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly BusTargetKey Bottle = BusTargetKey.Container(7);
    private int _nextId;
    private bool _refuse;

    [SetUp]
    public void SetUp() => (_nextId, _refuse) = (0, false);

    [Test]
    public void Link_DecidesTheContentAndKeepsBothRuleLists()
    {
        var draft = Fluid();
        draft.AddFluidSample(Mix((Water, 5)), 0, null);

        Assert.That(draft.EditsFluids, Is.True);
        Assert.That(draft.SetTarget(BusTargetKey.Item(5, 0), "shelf"), Is.True);

        Assert.That(draft.EditsFluids, Is.False);
        Assert.That(draft.Editing!.FluidRules, Has.Count.EqualTo(1), "linking for liquid again finds the rules");
    }

    [Test]
    public void Sample_BecomesOnePresenceConditionPerLiquid_AndASecondOneIsLocated()
    {
        var draft = Fluid();

        var added = draft.AddFluidSample(Mix((Water, 5), (Alcohol, 1)), 4, 0x112233);
        var again = draft.AddFluidSample(Mix((Water, 1), (Alcohol, 90)), 0, null);

        Assert.That((added.Status, added.Slot), Is.EqualTo((DraftAddStatus.Added, 4)));
        Assert.That((again.Status, again.Slot), Is.EqualTo((DraftAddStatus.Duplicate, 4)));
        var rule = draft.FluidRuleAt(4)!;
        Assert.That(rule.Conditions.Select(condition => condition.Operator), Is.All.EqualTo(PartitionOperator.Contains));
        Assert.That(rule.Conditions, Has.Count.EqualTo(2));
    }

    [Test]
    public void Rules_LandNearbySwapDuplicateAndGoTogether()
    {
        var draft = Fluid();
        draft.AddFluidSample(Mix((Water, 1)), 0, null);
        var second = draft.AddFluidSample(Mix((Alcohol, 1)), 0, null);
        Assert.That(second.Slot, Is.Not.Zero);
        var water = draft.RuleIdAt(0);

        Assert.That(draft.MoveRule(0, second.Slot), Is.True);
        Assert.That(draft.RuleIdAt(second.Slot), Is.EqualTo(water));
        var copy = draft.DuplicateRule(second.Slot);
        Assert.That(draft.RuleIdAt(copy.Slot), Is.Not.EqualTo(water));
        Assert.That(draft.FluidRuleAt(copy.Slot)!.Conditions, Is.EqualTo(draft.FluidRuleAt(second.Slot)!.Conditions));

        Assert.That(draft.RemoveRules(new[] { 0, second.Slot, copy.Slot }), Is.True);
        Assert.That(draft.Editing!.FluidRules, Is.Empty);
    }

    [Test]
    public void RefusedSave_LeavesTheRulesAsTheyWere()
    {
        var draft = Fluid();
        _refuse = true;

        Assert.That(draft.AddFluidSample(Mix((Water, 1)), 0, null).Status, Is.EqualTo(DraftAddStatus.NotSaved));
        Assert.That(draft.Editing!.FluidRules, Is.Empty);
        Assert.That(new BusFluidRuleEditor(draft, "new").AddConditions(new[] { Present(Water) }), Is.EqualTo("bus_save_failed"));
    }

    [Test]
    public void RulePage_StoresANewRuleWithItsFirstConditionAndKeepsTheLastOne()
    {
        var draft = Fluid();
        var page = new BusFluidRuleEditor(draft, "new", 3);
        Assert.That(page.Rule, Is.Null);
        Assert.That(page.SetName("early"), Is.True);
        Assert.That(draft.Editing!.FluidRules, Is.Empty, "opening the page stores nothing");

        Assert.That(page.AddConditions(new[] { Present(Water), Present(Alcohol) }), Is.Null);
        Assert.That((page.Rule!.Slot, page.Rule.Name), Is.EqualTo((3, "early")), "the name typed first is stored with the rule");
        Assert.That(page.Remove(page.Rows[0].Id), Is.Null);
        Assert.That(page.Remove(page.Rows[0].Id), Is.EqualTo("bus_fluid_rule_needs_condition"));
        Assert.That(page.Conditions.Single().Key, Is.EqualTo(Alcohol));

        Assert.That(page.SetName("  Spirits "), Is.True);
        Assert.That(page.Rule!.Name, Is.EqualTo("Spirits"));
        _refuse = true;
        Assert.That(page.SetName("Spirits"), Is.True, "leaving the field unchanged saves nothing and is no failure");
        Assert.That(page.SetName("Other"), Is.False);
        Assert.That(page.Name, Is.EqualTo("Spirits"));
    }

    [Test]
    public void SampleShares_LeaveRoomAndSkipWhatTheRuleHas()
    {
        var draft = Fluid();
        draft.AddFluidSample(Mix((Alcohol, 367), (Water, 633)), 0, null);
        var rule = draft.FluidRuleAt(0)!;

        var offered = FluidSampleConditions.Shares(rule.Sample!, rule.Conditions);
        Assert.That(offered, Is.EqualTo(new[]
        {
            new FluidCondition(Water, PartitionOperator.Range, 580_000, 690_000),
            new FluidCondition(Alcohol, PartitionOperator.Range, 310_000, 420_000),
        }), "largest first, five points either way in whole percentages");
        Assert.That(FluidRuleMatcher.Accepts(offered, rule.Sample!), Is.True);

        var page = new BusFluidRuleEditor(draft, rule.RuleId);
        Assert.That(page.AddConditions(offered.Take(1)), Is.Null);
        Assert.That(FluidSampleConditions.Shares(page.Rule!.Sample!, page.Conditions), Is.EqualTo(offered.Skip(1)));
        Assert.That(FluidSampleConditions.Shares(Mix((Water, 1)), Array.Empty<FluidCondition>()).Single(),
            Is.EqualTo(new FluidCondition(Water, PartitionOperator.Range, 950_000, 1_000_000)));
    }

    [Test]
    public void VolumeLimit_KeepsItsNumberWhenItsUnitChanges()
    {
        const QuantityKind Ceiling = QuantityKind.TargetCeiling;
        const QuantityKind Restock = QuantityKind.RestockThreshold;
        var editor = new QuantityRuleEditor(AdvancedLogisticsNode.ForFluid("w"));
        Assert.That(editor.Addable, Is.EqualTo(new[] { QuantityKind.SourceFloor, Ceiling, Restock }));
        Assert.That(editor.Add(QuantityKind.TransferChunk), Is.False, "liquid has no limit per pass");
        editor.Add(Ceiling);
        editor.Add(Restock);
        Assert.That(editor.SetUnit(Restock, FluidVolumeUnit.Microlitre), Is.EqualTo(QuantitySubmit.Changed));
        Assert.That(editor.Node.Get(Restock).IsPending, Is.True, "a limit without a number only changes its unit");

        Assert.That(editor.Submit(Ceiling, "1.5"), Is.EqualTo(QuantitySubmit.Changed));
        Assert.That(editor.Node.Get(Ceiling).Value, Is.EqualTo(1_500));
        Assert.That(editor.SetUnit(Ceiling, FluidVolumeUnit.Litre), Is.EqualTo(QuantitySubmit.Changed));
        Assert.That((editor.TextOf(Ceiling), editor.Node.Get(Ceiling).Value), Is.EqualTo(("1.5", (long?)1_500_000)));
        Assert.That(editor.SetUnit(Ceiling, FluidVolumeUnit.Litre), Is.EqualTo(QuantitySubmit.Unchanged));
        Assert.That(editor.Node.UnitOf(Restock), Is.EqualTo(FluidVolumeUnit.Microlitre), "the other limit keeps its unit");

        var items = new QuantityRuleEditor(new AdvancedLogisticsNode("i", QuantityLimit.Of(1)));
        Assert.That(items.SetUnit(QuantityKind.SourceFloor, FluidVolumeUnit.Litre), Is.EqualTo(QuantitySubmit.Rejected));
    }

    [TestCase("1.5", FluidVolumeUnit.Microlitre, TestName = "UnitChange_BelowOneMicrolitre_IsRefused")]
    [TestCase("1000001", FluidVolumeUnit.Litre, TestName = "UnitChange_AboveTheLargestVolume_IsRefused")]
    public void UnitChange_ThatMakesTheNumberInvalid_IsRefused(string number, FluidVolumeUnit unit)
    {
        var editor = new QuantityRuleEditor(AdvancedLogisticsNode.ForFluid("w"));
        editor.Add(QuantityKind.TargetCeiling);
        editor.Submit(QuantityKind.TargetCeiling, number);
        var before = editor.Node;

        Assert.That(editor.SetUnit(QuantityKind.TargetCeiling, unit), Is.EqualTo(QuantitySubmit.Rejected));
        Assert.That(editor.Node, Is.EqualTo(before));
        Assert.That(editor.Submit(QuantityKind.TargetCeiling, "0.0001"), Is.EqualTo(QuantitySubmit.Rejected), "nothing is smaller than 1 µL");
        Assert.That(editor.InvalidKey, Is.EqualTo("bus_quantity_volume_invalid"));
    }

    [Test]
    public void Overview_ShowsLiquidInVolumesAndPausesASlotItCannotRead()
    {
        var draft = Fluid();
        var slot = draft.Editing!;
        var text = BusConfigCodec.Encode(BusConfig.Of(new[] { slot }), IOBusKind.Import);
        var damaged = BusConfigCodec.Decode(string.Join("\n", text.Split('\n').Select(line =>
            line.StartsWith("slot:0\ttype", StringComparison.Ordinal) ? "slot:0\ttype\t9\tgas" : line)), IOBusKind.Import);
        var results = new Dictionary<int, BusRunResult> { [0] = new BusRunResult(1_500_000, 0, null) };

        var shown = Panel(draft.Config, results);
        Assert.That(shown.Slot(0)!.State, Is.EqualTo(BusSlotState.Connected));
        Assert.That(shown.Slot(0)!.Tooltip.Select(line => line.Key), Does.Contain("bus_slot_last_run_fluid").And.Contain("bus_slot_fluid_whitelist"));
        Assert.That(shown.Info.Select(line => line.Key), Does.Contain("bus_info_moved_fluid"));

        var paused = Panel(damaged, new Dictionary<int, BusRunResult>());
        Assert.That(paused.Slot(0)!.State, Is.EqualTo(BusSlotState.Paused));
        Assert.That(BusPanelState.EmptyListKey(IOBusKind.Import, slot), Is.EqualTo("bus_moves_all_fluid"));
        Assert.That(BusPanelState.EmptyListKey(IOBusKind.Export, slot), Is.EqualTo("bus_fluid_whitelist_empty"));
    }

    private BusDraft Fluid()
    {
        var draft = new BusDraft(IOBusKind.Import, BusConfig.Empty, false, () => new[] { (0, 0, 0), (1, 1, 0) }, () => "id" + _nextId++,
            (_, _) => !_refuse);
        draft.Open(0);
        Assert.That(draft.SetTarget(Bottle, "bottle", BusSlotContent.Fluids), Is.True);
        return draft;
    }

    private static BusPanelState Panel(BusConfig config, Dictionary<int, BusRunResult> results) =>
        BusPanelState.From(new BusPanelSnapshot(IOBusKind.Import, IOBusLayout.Create(), 0, config, true, "bus_status_online",
            new Dictionary<int, BusTargetStatus> { [0] = BusTargetStatus.Connected }, results, new HashSet<int>()));

    private static FluidCondition Present(FluidKey key) => new(key, PartitionOperator.Contains);

    private static FluidMixture Mix(params (FluidKey Key, long Amount)[] parts) =>
        FluidMixture.Of(parts.Select(part => new KeyValuePair<FluidKey, long>(part.Key, part.Amount)));
}
