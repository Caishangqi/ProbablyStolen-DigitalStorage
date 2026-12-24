using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Workbench;

[TestFixture]
public sealed class FluidPartitionEditorTests
{
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Salt = FluidKey.Of("salt");

    private Dictionary<int, FluidMixture> _buckets = null!;

    [SetUp]
    public void Build() => _buckets = new Dictionary<int, FluidMixture>();

    [Test]
    public void Duplicate_OfARuleThatCannotBeReadIsRefused()
    {
        var config = FluidPartitionConfig.Of(9, new[] { (0, FluidRuleSlot.FromSample(0, Mix((Water, 1)), "Water")) }, 1);
        Assert.That(FluidPartitionCodec.TryParse(FluidPartitionCodec.Format(config).Replace("water:has", "water:zzz"), 9, out var damaged), Is.True);
        Assert.That(damaged!.Slots.Single().IsDamaged, Is.True);
        var editor = Editor(damaged);

        Assert.That(editor.Duplicate(0, out _), Is.EqualTo(FluidEditorOutcome.Damaged));
        Assert.That(editor.Config.Slots.Count, Is.EqualTo(1));
    }

    [Test]
    public void TryCommitEdit_EncodingRefusalRestoresPreviousConfigAndAllowsAnotherEdit()
    {
        var name = new string('Һ', 60);
        var sample = Mix((Water, 1));
        var slots = new List<(int, FluidRuleSlot)>();
        var previous = FluidPartitionConfig.Empty(1000);
        for (var id = 0; id < 1000; id++)
        {
            slots.Add((id, FluidRuleSlot.FromSample(id, sample, name)));
            // Far below the limit the text is not worth encoding.
            if (id < 400) continue;
            var candidate = FluidPartitionConfig.Of(1000, slots, id + 1);
            if (!FluidPartitionCodec.TryFormat(candidate, out _)) break;
            previous = candidate;
        }
        var editor = Editor(previous);
        editor.Select(0);
        Assert.That(FluidPartitionCodec.TryFormat(previous, out _), Is.True);

        var saves = 0;
        bool Save(FluidPartitionConfig config)
        {
            if (!FluidPartitionCodec.TryFormat(config, out _)) return false;
            saves++;
            return true;
        }
        Assert.That(editor.TryCommitEdit(() => editor.SetNames(new string('Һ', FluidRuleSlot.MaxNameLength), name) == FluidEditorOutcome.Done, Save), Is.False);
        Assert.That(editor.Config, Is.SameAs(previous));
        Assert.That(editor.SelectedSlotId, Is.EqualTo(0));
        Assert.That(saves, Is.Zero);

        Assert.That(editor.TryCommitEdit(() => editor.SetNames("Water", null) == FluidEditorOutcome.Done, Save), Is.True);
        Assert.That(editor.Selected!.PartitionName, Is.EqualTo("Water"));
        Assert.That(saves, Is.EqualTo(1));
    }

    [Test]
    public void TryCommitEdit_UnconfirmedRemovalRestoresTheSelectionAndExactConfig()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));
        editor.AddSample(Mix((Water, 1)), 3, out _);
        editor.Select(0);
        var previous = editor.Config;

        Assert.That(editor.TryCommitEdit(() => editor.RemoveSelected() == FluidEditorOutcome.Done, _ => false), Is.False);

        Assert.That(editor.Config, Is.SameAs(previous));
        Assert.That(editor.SelectedSlotId, Is.EqualTo(0));
        Assert.That(editor.At(3), Is.SameAs(editor.Selected));
    }

    [Test]
    public void DroppedSample_CreatesASlotInTheCellItLandsOn()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));

        var outcome = editor.AddSample(Mix((Water, 900), (Alcohol, 100)), 4, out var position);

        Assert.That((outcome, position), Is.EqualTo((FluidEditorOutcome.Done, 4)));
        var slot = editor.At(4)!;
        Assert.That(slot.PartitionName, Is.EqualTo("mixed water"));
        Assert.That(slot.Conditions.Select(condition => condition.Key), Is.EquivalentTo(new[] { Alcohol, Water }));
        Assert.That(slot.Conditions.Select(condition => condition.Operator), Is.All.EqualTo(PartitionOperator.Contains));
        Assert.That((slot.AutoNameEnabled, slot.AutoNameMax), Is.EqualTo((true, 3)));
        Assert.That(editor.SampleOf(slot.SlotId)!.Total, Is.EqualTo(1_000), "The editor keeps the sample to show its shares.");
        Assert.That(editor.SampleOf(slot.SlotId + 1), Is.Null);
        Assert.That((editor.Used, editor.Capacity), Is.EqualTo((1, 9)));
    }

    [Test]
    public void SampleOnATakenCell_LandsInTheNearestFreeOne()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));
        editor.AddSample(Mix((Water, 1)), 4, out _);

        Assert.That(editor.LandingSlot(4), Is.EqualTo(1));
        Assert.That(editor.AddSample(Mix((Salt, 1)), 4, out var position), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(position, Is.EqualTo(1));
    }

    [Test]
    public void EmptySample_AsksForAnotherContainer()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));

        Assert.That(editor.AddSample(FluidMixture.Empty, 0, out var position), Is.EqualTo(FluidEditorOutcome.EmptySample));
        Assert.That((editor.Used, position), Is.EqualTo((0, -1)));
    }

    [Test]
    public void SampleOnAFullCell_IsRefused()
    {
        var editor = Editor(FluidPartitionConfig.Empty(1));
        editor.AddSample(Mix((Water, 1)), 0, out _);

        Assert.That(editor.LandingSlot(0), Is.EqualTo(-1));
        Assert.That(editor.AddSample(Mix((Salt, 1)), 0, out _), Is.EqualTo(FluidEditorOutcome.Full));
        Assert.That(editor.Duplicate(0, out _), Is.EqualTo(FluidEditorOutcome.Full));
    }

    [Test]
    public void Move_SwapsSlotsEvenWhenTheirBucketsHoldLiquid()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));
        editor.AddSample(Mix((Water, 1)), 0, out _);
        editor.AddSample(Mix((Salt, 1)), 5, out _);
        _buckets[0] = Mix((Water, 10));

        Assert.That(editor.StoredIn(0).Total, Is.EqualTo(10));
        Assert.That(editor.Move(0, 5), Is.True);
        Assert.That((editor.At(0)!.SlotId, editor.At(5)!.SlotId), Is.EqualTo((1, 0)));
        Assert.That(editor.Config.Slots.Select(slot => slot.SlotId), Is.EqualTo(new[] { 1, 0 }), "Grid order is match order.");
        Assert.That(editor.Move(5, 8), Is.True);
        Assert.That(editor.At(5), Is.Null);
        Assert.That(editor.Move(2, 3), Is.False, "No slot at the source cell.");
        Assert.That(editor.Move(8, 9), Is.False, "Outside the grid.");
    }

    [Test]
    public void RemoveMany_KeepsSlotsHoldingLiquidAndCountsThem()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));
        editor.AddSample(Mix((Water, 1)), 0, out _);
        editor.AddSample(Mix((Salt, 1)), 1, out _);
        editor.AddSample(Mix((Alcohol, 1)), 2, out _);
        _buckets[1] = Mix((Salt, 3));

        Assert.That(editor.RemoveMany(new[] { 0, 1, 2, 7 }, out var removed), Is.EqualTo(1));
        Assert.That(removed, Is.EqualTo(2));
        Assert.That(editor.Config.Slots.Single().SlotId, Is.EqualTo(1));
    }

    [Test]
    public void Clear_RemovesOnlyEmptyBuckets()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));
        editor.AddSample(Mix((Water, 1)), 0, out _);
        editor.AddSample(Mix((Salt, 1)), 3, out _);
        _buckets[1] = Mix((Salt, 3));

        Assert.That(editor.Clear(out var removed), Is.EqualTo(1));
        Assert.That(removed, Is.EqualTo(1));
        Assert.That(editor.At(3)!.SlotId, Is.EqualTo(1));
    }

    [Test]
    public void Duplicate_CopiesTheRuleToTheNearestFreeCellUnderANewId()
    {
        var editor = Sampled();
        editor.ReplaceCondition(0, Alcohol, PartitionOperator.Gt, 50_000);
        editor.SetNames("brew", "my brew");
        editor.SetColor(FluidColorMode.Custom, 0x112233);
        _buckets[0] = Mix((Water, 10), (Alcohol, 1));

        Assert.That(editor.Duplicate(0, out var position), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(position, Is.EqualTo(1));
        var source = editor.At(0)!;
        var copy = editor.At(1)!;
        Assert.That(copy.SlotId, Is.EqualTo(1));
        Assert.That(copy.Conditions, Is.EqualTo(source.Conditions));
        Assert.That((copy.PartitionName, copy.TerminalName, copy.CustomRgb), Is.EqualTo(("brew", "my brew", (int?)0x112233)));
        Assert.That(editor.HoldsLiquid(copy.SlotId), Is.False, "The copy starts with an empty bucket.");
        Assert.That(editor.Config.Slots.First(), Is.SameAs(source), "The earlier cell matches first.");
        Assert.That(editor.Duplicate(4, out _), Is.EqualTo(FluidEditorOutcome.NoSlot));
    }

    [Test]
    public void Liquids_AddPresenceConditions()
    {
        var editor = Sampled();

        Assert.That(editor.AddConditions(new[] { Present(Salt), Present(Water) }), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.Selected!.Conditions, Has.Count.EqualTo(4), "A liquid that already has a condition gets another.");
        Assert.That(editor.Selected.Conditions.Skip(2).Select(condition => (condition.Key, condition.Operator)),
            Is.EqualTo(new[] { (Salt, PartitionOperator.Contains), (Water, PartitionOperator.Contains) }));
        Assert.That(editor.AddConditions(System.Array.Empty<FluidCondition>()), Is.EqualTo(FluidEditorOutcome.Invalid));
    }

    [Test]
    public void EveryCondition_CanBeRemoved_LeavingASlotThatTakesAnyLiquid()
    {
        var editor = Sampled();

        Assert.That(editor.RemoveCondition(0), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.RemoveCondition(0), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.Selected!.Conditions, Is.Empty);
        Assert.That(editor.Selected.IsPartitioned, Is.False);
        Assert.That(editor.Issues(), Is.Empty);
        editor.Select(null);
        Assert.That(editor.AddConditions(new[] { Present(Salt) }), Is.EqualTo(FluidEditorOutcome.NoSlot));
    }

    [Test]
    public void Conditions_AreReplacedWithAnyOperator()
    {
        var editor = Sampled();

        Assert.That(editor.ReplaceCondition(0, Alcohol, PartitionOperator.Range, 50_000, 300_000), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.ReplaceCondition(1, Salt, PartitionOperator.NotContains, 0), Is.EqualTo(FluidEditorOutcome.Done));

        Assert.That(editor.Selected!.Conditions, Is.EqualTo(new[]
        {
            new FluidCondition(Alcohol, PartitionOperator.Range, 50_000, 300_000),
            new FluidCondition(Salt, PartitionOperator.NotContains),
        }));
    }

    [Test]
    public void BoundsThatDoNotFitTheOperator_AreRefused()
    {
        var editor = Sampled();
        var before = editor.Config;

        Assert.That(editor.ReplaceCondition(0, Alcohol, PartitionOperator.Range, 50_000, 1_000_001), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.ReplaceCondition(0, Alcohol, PartitionOperator.Ge, 1_000_001), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.ReplaceCondition(0, Alcohol, PartitionOperator.Eq, 10), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.Config, Is.SameAs(before));
    }

    [Test]
    public void Conditions_ThatNoBatchMeets_AreSavedAndReported()
    {
        var editor = Sampled();

        Assert.That(editor.ReplaceCondition(0, Alcohol, PartitionOperator.Gt, 700_000), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.ReplaceCondition(1, Water, PartitionOperator.Ge, 400_000), Is.EqualTo(FluidEditorOutcome.Done));

        Assert.That(editor.Issues().Select(issue => issue.Kind), Is.EqualTo(new[] { FluidRuleIssueKind.MinimumsOverWhole }));
        Assert.That(editor.Selected!.Conditions[1], Is.EqualTo(new FluidCondition(Water, PartitionOperator.Ge, 400_000)));
    }

    [Test]
    public void RangeStartingAboveItsEnd_IsSavedAndReported()
    {
        var editor = Sampled();

        Assert.That(editor.ReplaceCondition(0, Alcohol, PartitionOperator.Range, 300_000, 50_000), Is.EqualTo(FluidEditorOutcome.Done));

        Assert.That(editor.Selected!.Conditions[0], Is.EqualTo(new FluidCondition(Alcohol, PartitionOperator.Range, 300_000, 50_000)));
        Assert.That(editor.Issues().Select(issue => (issue.Kind, issue.Key)),
            Is.EqualTo(new[] { (FluidRuleIssueKind.Conflict, (FluidKey?)Alcohol) }));
    }

    [Test]
    public void SlotHoldingLiquid_ChangesItsRuleButStays()
    {
        var editor = Sampled();
        _buckets[editor.SelectedSlotId!.Value] = Mix((Water, 10), (Alcohol, 1));

        Assert.That(editor.HoldsLiquid(editor.SelectedSlotId!.Value), Is.True);
        Assert.That(editor.AddConditions(new[] { Present(Salt) }), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.Selected!.ListedLiquids, Does.Contain(Salt));
        Assert.That(editor.RemoveCondition(editor.Selected.Conditions.Count - 1), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.Selected!.ListedLiquids, Does.Not.Contain(Salt));
        Assert.That(editor.RemoveSelected(), Is.EqualTo(FluidEditorOutcome.HoldsLiquid));
        Assert.That(editor.SetNames("brew", "my brew"), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.SetColor(FluidColorMode.Custom, 0x112233), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.SetAutoName(false, 1), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.Stored().Total, Is.EqualTo(11));
        Assert.That((editor.Selected!.ManualName, editor.Selected.CustomRgb, editor.Selected.AutoNameEnabled),
            Is.EqualTo(("my brew", (int?)0x112233, false)));
    }

    [Test]
    public void BadNamesAndSettings_AreRefused()
    {
        var editor = Sampled();

        Assert.That(editor.SetNames(" ", null), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.SetNames(new string('x', 65), null), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.SetAutoName(true, FluidRuleSlot.MaxAutoNameMax + 1), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.SetAutoName(true, 0), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.SetAutoName(true, FluidRuleSlot.MaxAutoNameMax), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.SetColor(FluidColorMode.Custom, null), Is.EqualTo(FluidEditorOutcome.Invalid));
        Assert.That(editor.SetColor(FluidColorMode.Auto, null), Is.EqualTo(FluidEditorOutcome.Done));
    }

    [Test]
    public void RemovingAnEmptySlot_ClearsTheSelectionAndNeverReusesTheId()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));
        editor.AddSample(Mix((Water, 1)), 0, out _);
        editor.AddSample(Mix((Salt, 1)), 1, out _);
        editor.Select(0);

        Assert.That(editor.RemoveSelected(), Is.EqualTo(FluidEditorOutcome.Done));
        Assert.That(editor.SelectedSlotId, Is.Null);
        editor.AddSample(Mix((Alcohol, 1)), 0, out _);
        Assert.That(editor.At(0)!.SlotId, Is.EqualTo(2));
    }

    [Test]
    public void Edits_WithoutASlot_ReportIt()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));

        Assert.That(editor.ReplaceCondition(0, Water, PartitionOperator.Contains, 0), Is.EqualTo(FluidEditorOutcome.NoSlot));
        Assert.That(editor.SetNames("x", null), Is.EqualTo(FluidEditorOutcome.NoSlot));
        Assert.That(editor.RemoveSelected(), Is.EqualTo(FluidEditorOutcome.NoSlot));
        Assert.That(editor.Issues(), Is.Empty);
        Assert.That(editor.Stored().IsEmpty, Is.True);
    }

    private FluidPartitionEditor Sampled()
    {
        var editor = Editor(FluidPartitionConfig.Empty(9));
        editor.AddSample(Mix((Water, 900), (Alcohol, 100)), 0, out _);
        editor.Select(0);
        return editor;
    }

    private FluidPartitionEditor Editor(FluidPartitionConfig config) => new(config,
        id => _buckets.TryGetValue(id, out var bucket) ? bucket : FluidMixture.Empty, key => "mixed " + key.GetId(), 3);

    private static FluidMixture Mix(params (FluidKey Key, long Amount)[] parts) =>
        FluidMixture.Of(parts.Select(part => new KeyValuePair<FluidKey, long>(part.Key, part.Amount)));

    private static FluidCondition Present(FluidKey key) => new(key, PartitionOperator.Contains);
}
