using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;

namespace ProbablyStolen.DigitalStorage.Client.Tests;

[TestFixture]
public sealed class WorkbenchDraftTests
{
    private static readonly ItemKey Apple = new("item.apple");
    private static readonly ItemKey Pear = new("item.pear");
    private static readonly ItemKey Plum = new("item.plum");

    private static PartitionDraft Draft(int limit = 8, int columns = 4, PartitionConfig? baseline = null)
    {
        var next = 0;
        return new PartitionDraft(baseline ?? PartitionConfig.Empty, limit, columns, () => $"id{next++}");
    }

    [Test]
    public void AddSample_LocatesAnIdenticalDefaultRuleInsteadOfAddingOne()
    {
        var draft = Draft();
        var first = draft.AddSample(Apple, 2, detailed: false);
        var again = draft.AddSample(Apple, 0, detailed: false);

        Assert.That((first.Status, first.Slot), Is.EqualTo((DraftAddStatus.Added, 2)));
        Assert.That((again.Status, again.Slot), Is.EqualTo((DraftAddStatus.Duplicate, 2)));
        Assert.That(draft.Rules.Count, Is.EqualTo(1));
    }

    [Test]
    public void AddSample_OnAnOccupiedSlotGoesToTheNearestFreeSlot()
    {
        var draft = Draft();
        draft.AddSample(Apple, 0, detailed: false);

        var result = draft.AddSample(Pear, 0, detailed: false);

        Assert.That((result.Status, result.Slot), Is.EqualTo((DraftAddStatus.Added, 1)));
        Assert.That(draft.At(0)!.IsDefaultFor("item.apple"), Is.True, "The rule already there is never replaced.");
    }

    [Test]
    public void Changed_IsRaisedOncePerChangeAndNotForNoOps()
    {
        var draft = Draft();
        var changes = 0;
        draft.Changed += () => changes++;

        draft.AddSample(Apple, 0, detailed: false);
        Assert.That(changes, Is.EqualTo(1), "Adding a rule is saved.");
        draft.AddSample(Apple, 3, detailed: false);
        Assert.That(changes, Is.EqualTo(1), "Locating an identical rule changes nothing.");
        draft.Move(0, 2);
        draft.Move(2, 2);
        Assert.That(changes, Is.EqualTo(2), "A move to the same slot changes nothing.");
        draft.ToggleMode();
        draft.SetMode(PartitionMode.Blacklist);
        Assert.That(changes, Is.EqualTo(3), "Setting the current mode again changes nothing.");
        draft.Duplicate(2);
        draft.Remove(2);
        draft.Clear();
        draft.Clear();
        Assert.That(changes, Is.EqualTo(6), "Duplicate, remove and one clear each change the partition.");
        draft.SetRuleLimit(3);
        Assert.That(changes, Is.EqualTo(6), "The limit is not part of the stored partition.");
    }

    [Test]
    public void MarkSaved_KeepsTheRules()
    {
        var draft = Draft();
        draft.AddSample(Apple, 0, detailed: false);
        draft.AddSample(Pear, 1, detailed: false);
        draft.Remove(1);

        draft.MarkSaved(draft.ToConfig().With(revision: 4));

        Assert.That(draft.Baseline.Revision, Is.EqualTo(4));
        Assert.That(draft.Rules.Count, Is.EqualTo(1));
    }

    [Test]
    public void SetRuleLimit_FollowsModulesAndKeepsRulesAboveALowerLimit()
    {
        var draft = Draft(limit: 2);
        draft.AddSample(Apple, 0, detailed: false);
        draft.AddSample(Pear, 1, detailed: false);
        Assert.That(draft.CanAdd, Is.False);

        draft.SetRuleLimit(4);
        Assert.That((draft.CanAdd, draft.Capacity), Is.EqualTo((true, 4)), "A type limit module adds room at once.");

        draft.SetRuleLimit(1);
        Assert.That((draft.CanAdd, draft.Rules.Count, draft.Capacity), Is.EqualTo((false, 2, 2)),
            "A lower limit keeps every rule and stops additions.");
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => draft.SetRuleLimit(0)));
    }

    [Test]
    public void SetRuleLimit_RemovingARealRollRetainsRulesBeyondTheLegacyCap()
    {
        var tier = StorageTier.All[0];
        var roll = InstalledModule.TypeLimit(new TypeLimitRoll(ModuleQuality.Common, 8, 5));
        var upgraded = CellTypeLimit.Calculate(tier, UpgradeInventory.Empty.With(roll));
        var baseline = new PartitionConfig(PartitionMode.Whitelist, Enumerable.Range(0, 142)
            .Select(slot => PartitionRule.ForSample($"rule-{slot}", slot, new ItemKey($"item.type_{slot}"))));
        var draft = Draft(upgraded.PartitionRuleLimit, baseline: baseline);
        Assert.That((draft.RuleLimit, draft.CanAdd), Is.EqualTo((142, false)));

        draft.SetRuleLimit(CellTypeLimit.Calculate(tier, UpgradeInventory.Empty).PartitionRuleLimit);

        Assert.That((draft.RuleLimit, draft.Capacity, draft.CanAdd), Is.EqualTo((128, 142, false)));
        Assert.That(draft.Rules.Select(rule => rule.RuleId), Is.EqualTo(baseline.Rules.Select(rule => rule.RuleId)));
        Assert.That(draft.At(141)!.IsDefaultFor("item.type_141"), Is.True);
    }

    [Test]
    public void LandingSlot_IsWhereTheNextSampleLandsAndMinusOneWhenFull()
    {
        var draft = Draft(limit: 2);
        Assert.That(draft.LandingSlot(1), Is.EqualTo(1), "A free slot is the landing slot.");
        draft.AddSample(Apple, 1, detailed: false);
        var landing = draft.LandingSlot(1);
        Assert.That(landing, Is.EqualTo(0), "An occupied slot lands on the nearest free one.");
        Assert.That(draft.AddSample(Pear, 1, detailed: false).Slot, Is.EqualTo(landing), "The highlight and the add agree.");
        Assert.That(draft.LandingSlot(0), Is.EqualTo(-1), "Nothing lands once the limit is reached.");
    }

    [Test]
    public void Move_ToAnEmptySlotMovesAndToAnOccupiedSlotSwaps()
    {
        var draft = Draft();
        draft.AddSample(Apple, 0, detailed: false);
        draft.AddSample(Pear, 1, detailed: false);
        var appleId = draft.At(0)!.RuleId;

        Assert.That(draft.Move(0, 5), Is.True);
        Assert.That(draft.At(5)!.RuleId, Is.EqualTo(appleId));
        Assert.That(draft.Move(5, 1), Is.True);
        Assert.That(draft.At(1)!.RuleId, Is.EqualTo(appleId));
        Assert.That(draft.At(5)!.IsDefaultFor("item.pear"), Is.True);
        Assert.That(draft.Move(3, 4), Is.False, "An empty slot has nothing to move.");
    }

    [Test]
    public void Duplicate_RemoveAndClear()
    {
        var draft = Draft();
        draft.AddSample(Apple, 0, detailed: false);
        var copy = draft.Duplicate(0);
        Assert.That(copy.Status, Is.EqualTo(DraftAddStatus.Added));
        Assert.That(draft.At(copy.Slot)!.RuleId, Is.Not.EqualTo(draft.At(0)!.RuleId));

        Assert.That(draft.Remove(0), Is.True);
        Assert.That(draft.At(0), Is.Null);
        Assert.That(draft.Remove(0), Is.False, "An empty slot has nothing to remove.");

        draft.Clear();
        Assert.That(draft.Rules, Is.Empty);
    }

    [Test]
    public void LoweredLimit_KeepsRulesButStopsAdditions()
    {
        var stored = new PartitionConfig(PartitionMode.Whitelist,
            new[] { Apple, Pear, Plum }.Select((key, slot) => PartitionRule.ForSample($"r{slot}", slot * 3, key)), 4);
        var draft = Draft(limit: 2, baseline: stored);

        Assert.That(draft.Rules.Count, Is.EqualTo(3));
        Assert.That(draft.Capacity, Is.EqualTo(7), "Kept rules beyond the limit stay in their slots.");
        Assert.That(draft.CanAdd, Is.False);
        Assert.That(draft.AddSample(new ItemKey("item.kiwi"), 1, detailed: false).Status, Is.EqualTo(DraftAddStatus.Full));
        Assert.That(draft.Duplicate(0).Status, Is.EqualTo(DraftAddStatus.Full));
        draft.Remove(0);
        draft.Remove(3);
        Assert.That(draft.CanAdd, Is.True);
    }

    [Test]
    public void Rebase_TakesTheAppliedConfiguration()
    {
        var draft = Draft();
        draft.ToggleMode();
        Assert.That(draft.Mode, Is.EqualTo(PartitionMode.Blacklist));
        draft.AddSample(Apple, 0, detailed: false);

        draft.Rebase(new PartitionConfig(PartitionMode.Whitelist, Array.Empty<PartitionRule>(), 1));

        Assert.That((draft.Mode, draft.Rules.Count, draft.ToConfig().Revision), Is.EqualTo((PartitionMode.Whitelist, 0, 1)));
    }

    [Test]
    public void RuleDraft_StartsConditionsFromVisibleSampleValuesOnly()
    {
        var sample = new ItemAttributeSet(new Dictionary<string, AttributeValue>
        {
            ["item"] = AttributeValue.Of("item.poison"),
            ["heat"] = AttributeValue.Of(40L),
            ["type"] = AttributeValue.OfSet(new[] { "POISON", "DRUG" }),
            ["legality"] = AttributeValue.Of("high")
        }, hasHiddenFeatures: true);
        var rule = new RuleDraft(PartitionRule.ForSample("r0", 0, new ItemKey("item.poison")), sample);

        var heat = rule.AddCondition("heat");
        var types = rule.AddCondition("type");
        var legality = rule.AddCondition("legality");
        var stolen = rule.AddCondition("stolen");

        Assert.That((heat.Operator, heat.Target), Is.EqualTo((PartitionOperator.Eq, PartitionValue.Of(40))));
        Assert.That((types.Operator, types.Target), Is.EqualTo((PartitionOperator.Contains, (PartitionValue?)null)),
            "A sample with multiple types leaves the target unset.");
        Assert.That((legality.Operator, legality.Target), Is.EqualTo((PartitionOperator.Is, PartitionValue.Of("high"))));
        Assert.That((stolen.Operator, stolen.Target), Is.EqualTo((PartitionOperator.Is, (PartitionValue?)null)));
        Assert.That(rule.Validate(), Is.EqualTo(PartitionIssue.MissingValue));
    }

    [Test]
    public void RuleDraft_ClearSamplePreservesCurrentRowsAndStopsSeedingNewOnes()
    {
        var sample = new ItemAttributeSet(new Dictionary<string, AttributeValue>
        {
            ["heat"] = AttributeValue.Of(40L),
            ["legality"] = AttributeValue.Of("high")
        }, hasHiddenFeatures: false);
        var rule = new RuleDraft(PartitionRule.ForSample("r0", 0, Apple), sample) { Name = "unfinished" };
        var heat = rule.AddCondition("heat");
        rule.SetTarget(rule.Rows[1].Id, PartitionValue.Of(35));
        var legality = rule.AddCondition("legality");

        rule.ClearSample();

        Assert.Multiple((Action)(() =>
        {
            Assert.That(rule.Name, Is.EqualTo("unfinished"));
            Assert.That(rule.Rows[1], Is.SameAs(heat));
            Assert.That(heat.Target, Is.EqualTo(PartitionValue.Of(35)));
            Assert.That(legality.Target, Is.EqualTo(PartitionValue.Of("high")));
            Assert.That(rule.Validate(), Is.Null, "Existing values remain valid.");
        }));
        Assert.That(rule.AddCondition("heat").Target, Is.Null, "New rows no longer use the stale sample.");
    }

    [Test]
    public void RuleDraft_NeverFillsAnUnknownValueWithZero()
    {
        var rule = new RuleDraft(PartitionRule.ForSample("r0", 0, Apple), ItemAttributeSet.Unreadable);

        Assert.That(rule.AddCondition("heat").Target, Is.Null);
    }

    [Test]
    public void RuleDraft_ChangingTheFieldResetsTheRowAndRangesManageTheUpperBound()
    {
        var rule = new RuleDraft(PartitionRule.ForSample("r0", 0, Apple), null);
        rule.AddCondition("heat");
        rule.SetOperator(rule.Rows[1].Id, PartitionOperator.Range);
        rule.SetTarget(rule.Rows[1].Id, PartitionValue.Of(10));
        rule.SetUpper(rule.Rows[1].Id, PartitionValue.Of(20));
        Assert.That(rule.Validate(), Is.Null);

        rule.SetOperator(rule.Rows[1].Id, PartitionOperator.Lt);
        Assert.That(rule.Rows[1].Upper, Is.Null);
        Assert.Throws<InvalidOperationException>(new Action(() => rule.SetUpper(rule.Rows[1].Id, PartitionValue.Of(1))));
        Assert.Throws<ArgumentException>(new Action(() => rule.SetOperator(rule.Rows[1].Id, PartitionOperator.Contains)));

        rule.ChangeField(rule.Rows[1].Id, "legality");
        Assert.That((rule.Rows[1].Field.Id, rule.Rows[1].Operator, rule.Rows[1].Target),
            Is.EqualTo(("legality", PartitionOperator.Is, (PartitionValue?)null)));
    }

    [Test]
    public void RuleDraft_CopyPreservesUnfinishedRowsWithoutSharingEdits()
    {
        var original = new RuleDraft(PartitionRule.ForSample("r0", 4, Apple), null) { Name = "Pending" };
        original.AddCondition("heat");
        original.SetOperator(original.Rows[1].Id, PartitionOperator.Range);
        original.SetTarget(original.Rows[1].Id, PartitionValue.Of(10));

        var candidate = original.Copy();
        Assert.That(candidate.Validate(), Is.EqualTo(original.Validate()));
        Assert.That(candidate.Rows[1], Is.Not.SameAs(original.Rows[1]));
        candidate.Name = "Candidate";
        candidate.SetUpper(candidate.Rows[1].Id, PartitionValue.Of(20));

        Assert.That(candidate.Complete().RuleId, Is.EqualTo("r0"));
        Assert.That(original.Name, Is.EqualTo("Pending"));
        Assert.That(original.Rows[1].Upper, Is.Null);
        Assert.That(original.Validate(), Is.Not.Null);
    }

    [Test]
    public void RuleDraft_CompleteReturnsTheEditedRuleAndRefusesInvalidOnes()
    {
        var original = PartitionRule.ForSample("r0", 4, Apple);
        var rule = new RuleDraft(original, null) { Name = "  apples  " };
        rule.AddCondition("stolen");
        rule.SetOperator(rule.Rows[1].Id, PartitionOperator.IsNot);

        var done = rule.Complete();

        Assert.That((done.RuleId, done.Slot, done.Name, done.Conditions.Count), Is.EqualTo(("r0", 4, "apples", 2)));
        Assert.That(original.Conditions.Count, Is.EqualTo(1), "The stored rule is untouched until the overview applies.");

        rule.Remove(rule.Rows[1].Id);
        rule.Remove(rule.Rows[0].Id);
        Assert.That(rule.Validate(), Is.EqualTo(PartitionIssue.NoConditions));
        Assert.Throws<InvalidOperationException>(new Action(() => rule.Complete()));
    }

    [Test]
    public void RuleDraft_LintsAContradiction()
    {
        var rule = new RuleDraft(PartitionRule.ForSample("r0", 0, Apple), null);
        rule.AddCondition("stolen");
        rule.AddCondition("stolen");
        rule.SetOperator(rule.Rows[2].Id, PartitionOperator.IsNot);

        Assert.That(rule.Lint().Single().Kind, Is.EqualTo(PartitionWarningKind.NeverMatches));
    }

    [Test]
    public void Summary_JoinsLocalizedConditions()
    {
        var rule = new PartitionRule("r0", 0, null, null, new[]
        {
            new PartitionCondition("item", PartitionOperator.Is, PartitionValue.Of("item.poison")),
            new PartitionCondition("heat", PartitionOperator.Lt, PartitionValue.Of(40))
        });

        var text = RuleSummary.Describe(rule,
            (key, args) => key switch
            {
                "partition_field_item" => "Item",
                "partition_field_heat" => "Heat",
                "partition_summary_is" => $"{args[0]} is {args[1]}",
                "partition_summary_lt" => $"{args[0]} below {args[1]}%",
                "partition_summary_and" => ", and ",
                _ => key
            },
            (field, value) => field.Id == "item" ? "nightmare dust" : value.ToString());

        Assert.That(text, Is.EqualTo("Item is nightmare dust, and Heat below 40%"));
    }

    [Test]
    public void Session_DropsCallbacksAfterItEndsOrForAnotherTarget()
    {
        var cell = new object();
        var session = new PartitionSession(cell);

        Assert.That(session.Accepts(cell), Is.True);
        Assert.That(session.Accepts(new object()), Is.False);
        session.End();
        Assert.That(session.Accepts(cell), Is.False);
    }

    [Test]
    public void RemoveMany_RemovesSelectedRulesAsOneChange()
    {
        var draft = Draft();
        draft.AddSample(new ItemKey("item.apple"), 0, detailed: false);
        draft.AddSample(new ItemKey("item.pear"), 1, detailed: false);
        draft.AddSample(new ItemKey("item.plum"), 2, detailed: false);
        var changes = 0;
        draft.Changed += () => changes++;

        Assert.That(draft.RemoveMany(new[] { 0, 2, 2, 5 }), Is.True);
        Assert.That(draft.Rules.Select(rule => rule.Slot), Is.EqualTo(new[] { 1 }));
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(draft.RemoveMany(new[] { 7 }), Is.False);
    }
}
