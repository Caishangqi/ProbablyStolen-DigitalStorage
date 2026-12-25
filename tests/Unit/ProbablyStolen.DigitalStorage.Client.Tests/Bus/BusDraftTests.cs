using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Bus;

[TestFixture]
public sealed class BusDraftTests
{
    // A row of four slots: 0 1 2 3 at x = 0..3.
    private static readonly IReadOnlyList<(int Ordinal, int X, int Y)> Row = new[] { (0, 0, 0), (1, 1, 0), (2, 2, 0), (3, 3, 0) };

    private static BusDraft Draft(BusConfig? config = null, bool readOnly = false,
        Func<BusConfig, IReadOnlyList<(string Source, string Copy)>, bool>? save = null)
    {
        var next = 0;
        return new BusDraft(IOBusKind.Import, config ?? BusConfig.Empty, readOnly, () => Row, () => $"id{next++}", save);
    }

    private static BusSlotConfig Linked(int ordinal) =>
        BusSlotConfig.New(ordinal).With(target: BusTargetKey.Item(9, 0), lastPath: "shelf", name: "slot" + ordinal);

    private static PartitionRule Global() =>
        new("g", 0, null, null, new[] { new PartitionCondition(PartitionFieldRegistry.Stolen, PartitionOperator.Is) });

    [Test]
    public void EmptySlot_BecomesConfiguredWithItsFirstChange()
    {
        var draft = Draft();
        var changes = 0;
        draft.Changed += () => changes++;

        draft.Open(2);
        Assert.That(draft.Config.Count, Is.Zero, "opening alone stores nothing");
        Assert.That(draft.SetName("Fruit"), Is.True);

        Assert.That(draft.At(2)!.Name, Is.EqualTo("Fruit"));
        Assert.That(changes, Is.EqualTo(1));
    }

    [Test]
    public void Duplicate_CopiesToTheNearestEmptySlotWithoutTheLink()
    {
        var draft = Draft(BusConfig.Of(new[] { Linked(1), BusSlotConfig.New(2) }));

        var copy = draft.Duplicate(1);

        Assert.That((copy.Status, copy.Slot), Is.EqualTo((DraftAddStatus.Added, 0)));
        Assert.That(draft.At(0)!.Target, Is.Null);
        Assert.That(draft.At(0)!.LastPath, Is.Null);
        Assert.That(draft.At(0)!.Name, Is.EqualTo("slot1"));
        Assert.That(draft.At(1)!.Target, Is.Not.Null, "the source keeps its link");
    }

    [Test]
    public void Duplicate_WithoutAnEmptySlot_ChangesNothing()
    {
        var draft = Draft(BusConfig.Of(Row.Select(slot => BusSlotConfig.New(slot.Ordinal))));
        var changes = 0;
        draft.Changed += () => changes++;

        Assert.That(draft.Duplicate(1).Status, Is.EqualTo(DraftAddStatus.Full));
        Assert.That(changes, Is.Zero);
    }

    [Test]
    public void Move_SwapsWholeConfigurations()
    {
        var draft = Draft(BusConfig.Of(new[] { Linked(0), BusSlotConfig.New(3).With(name: "other") }));

        Assert.That(draft.Move(0, 3), Is.True);

        Assert.That(draft.At(3)!.Name, Is.EqualTo("slot0"));
        Assert.That(draft.At(3)!.Target, Is.EqualTo(BusTargetKey.Item(9, 0)));
        Assert.That(draft.At(0)!.Name, Is.EqualTo("other"));
        Assert.That(draft.Move(1, 2), Is.False, "an empty source has nothing to move");
    }

    [Test]
    public void BatchDeleteAndClearLinks_ActOnEverySelectedSlot()
    {
        var draft = Draft(BusConfig.Of(new[] { Linked(0), Linked(1), Linked(2) }));
        var changes = 0;
        draft.Changed += () => changes++;

        Assert.That(draft.ClearLinks(new[] { 0, 1 }), Is.True);
        Assert.That(draft.Config.Slots.Select(slot => slot.Target != null), Is.EqualTo(new[] { false, false, true }));
        Assert.That(draft.At(0)!.Name, Is.EqualTo("slot0"), "clearing a link keeps the looks");
        Assert.That(draft.Delete(new[] { 1, 2 }), Is.True);
        Assert.That(draft.Config.Slots.Select(slot => slot.Ordinal), Is.EqualTo(new[] { 0 }));
        Assert.That(changes, Is.EqualTo(2));
    }

    [Test]
    public void SetEnabled_ActsOnEveryConfiguredSlotAsOneSave()
    {
        var saves = 0;
        var draft = Draft(BusConfig.Of(new[] { Linked(0), Linked(1).With(enabled: false), Linked(2) }), save: (_, _) => ++saves > 0);

        Assert.That(draft.SetEnabled(new[] { 0, 1, 3 }, false), Is.True);
        Assert.That(draft.Config.Slots.Select(slot => (slot.Ordinal, slot.Enabled)), Is.EqualTo(new[] { (0, false), (1, false), (2, true) }));
        Assert.That(draft.At(0)!.Target, Is.Not.Null, "a slot that is off keeps its link");
        Assert.That(draft.SetEnabled(new[] { 0, 1 }, false), Is.False, "nothing changed");
        Assert.That(saves, Is.EqualTo(1));

        draft.Open(0);
        Assert.That(draft.SetEnabled(true), Is.True);
        Assert.That(draft.At(0)!.Enabled, Is.True);
        Assert.That(Draft(draft.Config, readOnly: true).SetEnabled(new[] { 0 }, false), Is.False);
    }

    [Test]
    public void Switch_MovesWithTheSlotButACopyStartsOn()
    {
        var draft = Draft(BusConfig.Of(new[] { Linked(0).With(enabled: false) }));

        Assert.That(draft.Move(0, 3), Is.True);
        Assert.That(draft.At(3)!.Enabled, Is.False);
        Assert.That(draft.At(draft.Duplicate(3).Slot)!.Enabled, Is.True);
    }

    [TestCase(new[] { true }, false, "bus_switch_on", "bus_switch_turn_off")]
    [TestCase(new[] { false }, true, "bus_switch_off", "bus_switch_turn_on")]
    [TestCase(new[] { true, true }, false, "bus_switch_on", "bus_switch_turn_off_many")]
    [TestCase(new[] { true, false }, false, "bus_switch_mixed", "bus_switch_turn_off_many")]
    [TestCase(new[] { false, false }, true, "bus_switch_off", "bus_switch_turn_on_many")]
    public void Switch_TurnsOffWhileAnySlotIsOn(bool[] slots, bool turnsOn, string state, string press)
    {
        var read = BusSlotSwitch.Of(slots.Select((enabled, at) => Linked(at).With(enabled: enabled)))!.Value;

        Assert.That(read.TurnsOn, Is.EqualTo(turnsOn));
        Assert.That(read.Appearance.IconKey, Is.EqualTo(turnsOn ? BusSlotSwitch.OffIcon : BusSlotSwitch.OnIcon));
        Assert.That(read.Appearance.TooltipArgKey, Is.EqualTo(state));
        Assert.That(read.Appearance.DetailKeys, Is.EqualTo(new[] { press }));
        Assert.That(BusSlotSwitch.Of(Array.Empty<BusSlotConfig>()), Is.Null);
    }

    [Test]
    public void SlotSettings_AreStoredOnTheOpenSlot()
    {
        var draft = Draft();
        draft.Open(1);

        draft.SetTarget(BusTargetKey.Store(StoreGrid.Back), "back room");
        draft.SetColor(new BusSlotColor(1, 2, 3));
        var appearance = Appearance("red");
        draft.SetAppearance(appearance);
        draft.ToggleMode();

        var slot = draft.At(1)!;
        Assert.That((slot.Target, slot.LastPath, slot.Color, slot.Appearance, slot.Mode),
            Is.EqualTo(((BusTargetKey?)BusTargetKey.Store(StoreGrid.Back), "back room", new BusSlotColor(1, 2, 3), appearance,
                PartitionMode.Blacklist)));
        draft.ClearAppearance();
        draft.ClearTarget();
        Assert.That((draft.At(1)!.Appearance, draft.At(1)!.Target), Is.EqualTo(((BusSlotAppearance?)null, (BusTargetKey?)null)));
    }

    [Test]
    public void MoveAndDuplicate_PreserveIndependentPicturesWithTheSameBaseSprite()
    {
        var first = Appearance("red");
        var second = Appearance("green");
        var draft = Draft(BusConfig.Of(new[] { Linked(0).With(appearance: first), Linked(1).With(appearance: second) }));

        Assert.That(draft.Duplicate(1).Slot, Is.EqualTo(2));
        Assert.That(draft.Move(0, 1), Is.True);
        Assert.That(draft.At(0)!.Appearance, Is.SameAs(second));
        Assert.That(draft.At(1)!.Appearance, Is.SameAs(first));
        Assert.That(draft.At(2)!.Appearance, Is.SameAs(second));
        draft.Open(0);
        Assert.That(draft.SetAppearance(first), Is.True);
        Assert.That(draft.At(0)!.Appearance, Is.SameAs(first));
        Assert.That(draft.At(2)!.Appearance, Is.SameAs(second));
    }

    private static BusSlotAppearance Appearance(string overlay) => BusSlotAppearance.Create(new[]
    {
        new BusAppearanceLayer(new BusSpriteReference(BusSpriteKind.Atlas, "fruit", "apple"), 0, 0, 16, 16, 0, false, false, 1, 1, 1, 1),
        new BusAppearanceLayer(new BusSpriteReference(BusSpriteKind.Mod, "mod", overlay), 1, 2, 6, 8, 90, true, false, 1, 1, 1, 1)
    })!;

    [Test]
    public void ItemList_EditsReachTheSlot()
    {
        var draft = Draft();
        draft.Open(0);

        draft.List!.AddSample(new ItemKey("apple"), 4, detailed: false);
        draft.List.AddSample(new ItemKey("pear"), 4, detailed: false);

        // The second drop lands on the nearest free slot, the smaller one on a tie.
        Assert.That(draft.At(0)!.ItemRules.Select(rule => rule.Slot), Is.EqualTo(new[] { 3, 4 }));
        draft.List.Remove(4);
        Assert.That(draft.At(0)!.ItemRules.Select(rule => rule.Slot), Is.EqualTo(new[] { 3 }));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void RemoveManyRules_LeavesUnselectedRulesAndSavesOnce(IOBusKind kind)
    {
        var linked = Linked(0);
        var rules = new[] { "apple", "pear", "plum" }.Select((id, index) => PartitionRule.ForSample(id, index, new ItemKey(id)));
        var slot = linked.With(itemRules: rules, globalRules: new[] { Global() });
        var draft = new BusDraft(kind, BusConfig.Of(new[] { slot, Linked(1) }), false, () => Row, () => "id");
        draft.Open(0);
        var changes = 0;
        draft.Changed += () => changes++;

        Assert.That(draft.List!.RemoveMany(new[] { 0, 2 }), Is.True);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(draft.At(0)!.ItemRules.Select(rule => (rule.RuleId, rule.Slot)), Is.EqualTo(new[] { ("pear", 1) }));
        Assert.That(draft.At(0)!.GlobalRules.Single().RuleId, Is.EqualTo("g"));
        Assert.That(draft.At(0)!.Target, Is.EqualTo(linked.Target));
        Assert.That(draft.At(1)!.Name, Is.EqualTo("slot1"));
    }

    [Test]
    public void GlobalRules_AreAddedReplacedAndRemovedInOrder()
    {
        var draft = Draft();
        draft.Open(0);
        var incomplete = new PartitionRule("x", 0, null, null, Array.Empty<PartitionCondition>());

        Assert.That(draft.AddGlobal(incomplete), Is.False);
        Assert.That(draft.AddGlobal(Global()), Is.True);
        Assert.That(draft.AddGlobal(Global().With(ruleId: "h")), Is.True);
        Assert.That(draft.ReplaceGlobal(Global().With(name: "named")), Is.True);
        Assert.That(draft.At(0)!.GlobalRules.Select(rule => (rule.RuleId, rule.Slot, rule.Name)),
            Is.EqualTo(new[] { ("g", 0, "named"), ("h", 1, (string?)null) }));
        Assert.That(draft.RemoveGlobal("g"), Is.True);
        Assert.That(draft.At(0)!.GlobalRules.Select(rule => (rule.RuleId, rule.Slot)), Is.EqualTo(new[] { ("h", 0) }));
    }

    [Test]
    public void DuplicateSlot_SavesEachCopiedItemRuleWithTheNewSlot()
    {
        var events = new List<string>();
        IReadOnlyList<(string Source, string Copy)>? copied = null;
        var draft = Draft(save: (_, pairs) =>
        {
            events.Add("save");
            copied = pairs;
            return true;
        });
        draft.Open(1);
        draft.List!.AddSample(new ItemKey("apple"), 0, detailed: false);
        draft.List.AddSample(new ItemKey("pear"), 1, detailed: false);
        Assert.That(draft.AddGlobal(Global()), Is.True);
        draft.Close();
        var sources = draft.At(1)!.ItemRules.Select(rule => rule.RuleId).ToArray();
        events.Clear();
        draft.Changed += () => events.Add("changed");

        Assert.That(draft.Duplicate(1).Slot, Is.EqualTo(0));

        Assert.That(events, Is.EqualTo(new[] { "save", "changed" }));
        Assert.That(copied!.Select(pair => pair.Source), Is.EqualTo(sources));
        Assert.That(copied!.Select(pair => pair.Copy), Is.EqualTo(draft.At(0)!.ItemRules.Select(rule => rule.RuleId)));
        Assert.That(copied!.Select(pair => pair.Copy), Has.No.AnyOf(sources));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DuplicateRule_OnlyAddsTheNewRuleAfterSaving(bool saved)
    {
        var slot = Linked(0).With(itemRules: new[] { PartitionRule.ForSample("source", 0, new ItemKey("apple")) });
        IReadOnlyList<(string Source, string Copy)>? copied = null;
        var draft = Draft(BusConfig.Of(new[] { slot }), save: (_, pairs) =>
        {
            copied = pairs;
            return saved;
        });
        draft.Open(0);
        var list = draft.List!;
        var changes = 0;
        draft.Changed += () => changes++;

        var result = draft.DuplicateRule(0);

        var expected = saved ? new[] { "source", "id0" } : new[] { "source" };
        Assert.That(copied, Is.EqualTo(new[] { ("source", "id0") }));
        Assert.That(result.Status, Is.EqualTo(saved ? DraftAddStatus.Added : DraftAddStatus.NotSaved));
        Assert.That(draft.At(0)!.ItemRules.Select(rule => rule.RuleId), Is.EqualTo(expected));
        Assert.That(list.Rules.Select(rule => rule.RuleId), Is.EqualTo(expected));
        Assert.That(changes, Is.EqualTo(saved ? 1 : 0));
    }

    [Test]
    public void ReadOnlyDraft_RefusesEveryWrite()
    {
        var stored = BusConfig.Of(new[] { Linked(0) });
        var draft = Draft(stored, readOnly: true);
        var changes = 0;
        draft.Changed += () => changes++;
        draft.Open(0);

        Assert.That(draft.SetName("x"), Is.False);
        Assert.That(draft.Delete(new[] { 0 }), Is.False);
        Assert.That(draft.ClearLinks(new[] { 0 }), Is.False);
        Assert.That(draft.Duplicate(0).Status, Is.EqualTo(DraftAddStatus.NotSaved));
        Assert.That(draft.Move(0, 1), Is.False);
        Assert.That(draft.AddGlobal(Global()), Is.False);
        draft.List!.AddSample(new ItemKey("apple"), 0, detailed: false);

        Assert.That(draft.List.Rules, Is.Empty, "the list drops changes the bus cannot store");
        Assert.That(BusConfigCodec.SameAs(draft.Config, stored, draft.Kind), Is.True);
        Assert.That(changes, Is.Zero);
    }
}
