using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusConfigCodecTests
{
    private static PartitionRule ItemRule(string id, int slot) => PartitionRule.ForSample(id, slot, new ItemKey("item" + slot));

    private static BusFluidRule FluidRule(string id, int slot) => new(id, slot, new[]
    {
        new FluidCondition(Water, PartitionOperator.Ge, 900_000), new FluidCondition(Salt, PartitionOperator.NotContains),
    }, "净水\t1", 0x102030);

    private static BusSlotConfig Items(int ordinal, PartitionMode mode = PartitionMode.Whitelist) => BusSlotConfig.New(ordinal).With(
        target: BusTargetKey.Item(77, 2), lastPath: "店面 / 1", name: "水果\t名", mode: mode, content: BusSlotContent.Items,
        itemRules: new[] { ItemRule("a", 0), ItemRule("b", 4) });

    private static BusSlotConfig Liquids(int ordinal, PartitionMode mode = PartitionMode.Whitelist) => BusSlotConfig.New(ordinal).With(
        target: BusTargetKey.Container(91), lastPath: "桶", mode: mode, content: BusSlotContent.Fluids,
        fluidRules: new[] { FluidRule("f", 2), FluidRule("g", 7) });

    private static string Text(params BusSlotConfig[] slots) =>
        BusConfigCodec.Encode(BusConfig.Of(slots, BusSchedulingMode.RoundRobin), IOBusKind.Import);

    private static BusConfig Decode(string text) => BusConfigCodec.Decode(text, IOBusKind.Import);

    // Replaces the payload of the one record of this owner and kind that contains the marker.
    private static string Damage(string text, string owner, string kind, string payload = "%%", string marker = "")
    {
        var lines = text.Split('\n');
        var at = Array.FindIndex(lines, line => line.StartsWith(owner + "\t" + kind + "\t") && line.Contains(marker));
        Assert.That(at, Is.GreaterThanOrEqualTo(0));
        lines[at] = string.Join("\t", owner, kind, "1", payload);
        return string.Join("\n", lines);
    }

    [Test]
    public void ItemAndFluidSlots_RoundTrip()
    {
        var text = Text(Items(3), Liquids(5));
        var read = Decode(text);

        Assert.That(BusConfigCodec.Encode(read, IOBusKind.Import), Is.EqualTo(text));
        Assert.That((read.Scheduling, read.UnreadCount), Is.EqualTo((BusSchedulingMode.RoundRobin, 0)));
        Assert.That(read.TryGet(5, out var liquids), Is.True);
        Assert.That((liquids.Content, liquids.Target, liquids.LastPath), Is.EqualTo((BusSlotContent.Fluids, BusTargetKey.Container(91), "桶")));
        Assert.That(liquids.FluidRules, Is.EqualTo(new[] { FluidRule("f", 2), FluidRule("g", 7) }));
        Assert.That(read.TryGet(3, out var items) && items.ItemRules.Select(rule => rule.RuleId).SequenceEqual(new[] { "a", "b" }), Is.True);
        Assert.That(items.Name, Is.EqualTo("水果\t名"));
    }

    [Test]
    public void FluidSample_IsAnOptionalLastField()
    {
        var sampled = BusFluidRule.FromSample("s", 1, Mix((Water, 5_000_000_000), (Salt, 3)), 0x102030);
        var text = Text(BusSlotConfig.New(0).With(content: BusSlotContent.Fluids, fluidRules: new[] { FluidRule("f", 0), sampled }));

        Assert.That(Decode(text).TryGet(0, out var slot), Is.True);
        Assert.That(slot.FluidRules.Select(rule => rule.Sample), Is.EqualTo(new[] { null, sampled.Sample }));
        Assert.That(slot.FluidRules[1].WithName("n").At(4).Sample, Is.EqualTo(sampled.Sample));

        foreach (var broken in new[] { "", "water", "water:0", "water:-1", "water:1,water:2", "water:99999999999999999999" })
        {
            var read = Decode(Damage(text, "slot:0", "fluid.rule", "x\t3\t-\t-\twater:has\t" + broken, "102030"));
            Assert.That(read.TryGet(0, out var damaged) && damaged.UnreadCount == 1, Is.True, broken);
        }
    }

    [Test]
    public void RuleInATakenCell_StaysUnreadAfterTheOtherIsRemoved()
    {
        var text = Damage(Text(Items(3).With(globalRules: new[] { ItemRule("z", 0) })), "slot:3", "item.rule",
            PartitionRuleCodec.EncodeBusRule(ItemRule("c", 0)), PartitionRuleCodec.EncodeBusRule(ItemRule("b", 4)));
        Assert.That(Decode(text).TryGet(3, out var slot), Is.True);
        Assert.That((slot.ItemRules.Count, slot.UnreadCount), Is.EqualTo((1, 1)));

        var saved = Text(slot.With(itemRules: Array.Empty<PartitionRule>()));

        Assert.That(BusConfigCodec.Encode(Decode(saved), IOBusKind.Import), Is.EqualTo(saved));
        Assert.That(Decode(saved).TryGet(3, out var read) && read.ItemRules.Count == 0, Is.True);
    }

    [Test]
    public void EveryLeaf_HasItsOwnLine()
    {
        var kinds = Text(Items(3), Liquids(5)).Split('\n').Skip(1).Select(line => string.Join(" ", line.Split('\t').Take(3)));

        Assert.That(kinds, Is.EqualTo(new[]
        {
            "bus scheduling 1",
            "slot:3 type 1", "slot:3 link 1", "slot:3 view 1", "slot:3 mode 1", "slot:3 item.rule 1", "slot:3 item.rule 1",
            "slot:5 type 1", "slot:5 link 1", "slot:5 view 1", "slot:5 mode 1", "slot:5 fluid.rule 1", "slot:5 fluid.rule 1",
        }));
    }

    [Test]
    public void DamagedFluidRule_LeavesItemSlotsAndTheOtherRuleAlone()
    {
        var damaged = Damage(Text(Items(3), Liquids(5)), "slot:5", "fluid.rule");
        var read = Decode(damaged);

        Assert.That(read.TryGet(3, out var items) && items.UnreadCount == 0 && items.ItemRules.Count == 2, Is.True);
        Assert.That(read.TryGet(5, out var liquids), Is.True);
        Assert.That((liquids.FluidRules.Count, liquids.UnreadCount, liquids.Fault), Is.EqualTo((1, 1, BusSlotFault.None)));
        Assert.That(BusConfigCodec.Encode(read.With(items.With(clearName: true)), IOBusKind.Import), Does.Contain("slot:5\tfluid.rule\t1\t%%"));
    }

    [Test]
    public void BlacklistWithADamagedRule_IsPausedUntilItIsDiscarded()
    {
        var read = Decode(Damage(Text(Items(0, PartitionMode.Blacklist)), "slot:0", "item.rule"));

        Assert.That(read.TryGet(0, out var slot), Is.True);
        Assert.That(slot.Fault, Is.EqualTo(BusSlotFault.Rules));
        Assert.That(slot.With(name: "x").Fault, Is.EqualTo(BusSlotFault.Rules));
        Assert.That(read.DiscardUnread(0).TryGet(0, out var repaired), Is.True);
        Assert.That((repaired.Fault, repaired.UnreadCount, repaired.Target), Is.EqualTo((BusSlotFault.None, 0, (BusTargetKey?)null)));
    }

    [Test]
    public void WhitelistWhoseOnlyRuleIsDamaged_NeverMovesEverything()
    {
        var one = BusSlotConfig.New(0).With(target: BusTargetKey.Item(1, 0), itemRules: new[] { ItemRule("a", 0) });
        var read = Decode(Damage(Text(one), "slot:0", "item.rule"));

        Assert.That(read.TryGet(0, out var slot) && slot.HasNoRules && slot.Fault == BusSlotFault.Rules, Is.True);
    }

    [Test]
    public void DamagedRulesOfTheOtherContent_DoNotPauseTheSlot()
    {
        var both = Items(0).With(fluidRules: new[] { FluidRule("f", 0) });
        var read = Decode(Damage(Text(both), "slot:0", "fluid.rule"));

        Assert.That(read.TryGet(0, out var slot), Is.True);
        Assert.That((slot.Fault, slot.UnreadCount), Is.EqualTo((BusSlotFault.None, 1)));
    }

    [TestCase("type", BusSlotFault.Content)]
    [TestCase("mode", BusSlotFault.Mode)]
    [TestCase("link", BusSlotFault.None)]
    [TestCase("view", BusSlotFault.None)]
    public void DamagedLeaf_IsKeptAndAffectsOnlyItsMeaning(string kind, BusSlotFault fault)
    {
        var damaged = Damage(Text(Items(0), Items(1).With(itemRules: new[] { ItemRule("c", 0) })), "slot:0", kind, "gas");
        var read = Decode(damaged);

        Assert.That(read.TryGet(0, out var slot), Is.True);
        Assert.That(slot.Fault, Is.EqualTo(fault));
        Assert.That(slot.ItemRules, Has.Count.EqualTo(2));
        Assert.That(slot.Target == null, Is.EqualTo(kind == "link"));
        Assert.That(slot.Name == null, Is.EqualTo(kind == "view"));
        Assert.That(BusConfigCodec.Encode(read, IOBusKind.Import), Does.Contain($"slot:0\t{kind}\t1\tgas"));
        Assert.That(read.TryGet(1, out var other) && other.UnreadCount == 0, Is.True);

        var replaced = slot.With(target: BusTargetKey.Container(4), content: BusSlotContent.Fluids, mode: PartitionMode.Whitelist, name: "n");
        Assert.That((replaced.Fault, replaced.UnreadCount), Is.EqualTo((BusSlotFault.None, 0)));
    }

    [Test]
    public void Switch_IsSavedOnlyWhileTheSlotIsOff()
    {
        var on = Text(Items(0));
        var off = Text(Items(0).With(enabled: false));

        Assert.That(on, Does.Not.Contain("\tswitch\t"));
        Assert.That(Decode(on).Slots.Single().Enabled, Is.True);
        Assert.That(off, Does.Contain("slot:0\tswitch\t1\toff"));
        var read = Decode(off);
        Assert.That((read.Slots.Single().Enabled, read.UnreadCount), Is.EqualTo((false, 0)));
        Assert.That(BusConfigCodec.Encode(read, IOBusKind.Import), Is.EqualTo(off));
        Assert.That(Text(read.Slots.Single().With(name: "n", ordinal: 4)), Does.Contain("slot:4\tswitch\t1\toff"));
    }

    [TestCase("slot:0\tswitch\t1\tgas")]
    [TestCase("slot:0\tswitch\t2\toff")]
    [TestCase("slot:0\tswitch\t1\toff\nslot:0\tswitch\t1\toff")]
    public void UnreadableSwitch_PausesTheSlotUntilItIsPressed(string lines)
    {
        var read = Decode(Text(Items(0)) + "\n" + lines).Slots.Single();

        Assert.That(read.Fault, Is.EqualTo(BusSlotFault.Switch));
        foreach (var enabled in new[] { true, false })
        {
            var pressed = read.With(enabled: enabled);
            Assert.That((pressed.Enabled, pressed.Fault, pressed.UnreadCount), Is.EqualTo((enabled, BusSlotFault.None, 0)));
        }
    }

    [TestCase("type", BusSlotFault.Content)]
    [TestCase("mode", BusSlotFault.Mode)]
    public void MissingOrRepeatedRequiredLeaf_PausesTheSlot(string kind, BusSlotFault fault)
    {
        var lines = Text(Items(0)).Split('\n');
        var line = lines.Single(entry => entry.StartsWith("slot:0\t" + kind + "\t"));

        Assert.That(Decode(string.Join("\n", lines.Where(entry => entry != line))).Slots.Single().Fault, Is.EqualTo(fault));
        Assert.That(Decode(string.Join("\n", lines.Append(line))).Slots.Single().Fault, Is.EqualTo(fault));
    }

    [Test]
    public void LaterVersionsAndUnknownKinds_ArePreserved()
    {
        var text = Text(Items(0)) + "\nslot:0\tsound\t3\tding\nbus\tenergy\t1\tlow";
        var read = Decode(text);

        Assert.That((read.UnreadCount, read.Slots.Single().Fault), Is.EqualTo((2, BusSlotFault.None)));
        Assert.That(BusConfigCodec.Encode(read, IOBusKind.Import), Is.EqualTo(text));
        var later = text.Replace("slot:0\ttype\t1\titem", "slot:0\ttype\t2\titem");
        Assert.That(Decode(later).Slots.Single().Fault, Is.EqualTo(BusSlotFault.Content));
    }

    [Test]
    public void LineThatNamesNoSlot_PausesOnlySlotsItCouldWiden()
    {
        var everything = BusSlotConfig.New(2).With(target: BusTargetKey.Item(5, 0));
        var read = Decode(Text(Items(0), Items(1, PartitionMode.Blacklist), everything) + "\nitem.rule garbage");

        Assert.That(read.Slots.Select(slot => slot.Fault), Is.EqualTo(new[] { BusSlotFault.None, BusSlotFault.Rules, BusSlotFault.Rules }));
        var discarded = read.DiscardUnread(1);
        Assert.That(discarded.UnreadCount, Is.Zero);
        Assert.That(discarded.Slots.Select(slot => slot.Target != null), Is.EqualTo(new[] { true, false, false }),
            "a slot only the lost line held back must be linked again by the player");
        Assert.That(discarded.Slots.All(slot => slot.Fault == BusSlotFault.None), Is.True);
    }

    [Test]
    public void DamagedHeaderOrGarbage_NeverFails()
    {
        Assert.That(Decode("whatever").Count, Is.Zero);
        var text = Text(Items(0));
        var read = Decode("x" + text);
        Assert.That(read.Slots.Single().ItemRules, Has.Count.EqualTo(2));
        Assert.That(Decode(BusConfigCodec.Encode(read, IOBusKind.Import)).Slots.Single().ItemRules, Has.Count.EqualTo(2));
    }

    [Test]
    public void MovingASlot_TakesItsUnreadRecordsAlong()
    {
        var read = Decode(Damage(Text(Items(0)), "slot:0", "item.rule", marker: "YQ=="));
        var moved = read.Without(0).With(read.Slots.Single().With(ordinal: 6));

        Assert.That(BusConfigCodec.Encode(moved, IOBusKind.Import), Does.Contain("slot:6\titem.rule\t1\t%%").And.Not.Contain("slot:0"));
    }

    [Test]
    public void ExportBus_RefusesBlacklistsAndImportRefusesRandomOrder()
    {
        Assert.Throws<ArgumentException>(new Action(() => BusConfigCodec.Encode(BusConfig.Of(new[] { Items(0, PartitionMode.Blacklist) }), IOBusKind.Export)));
        Assert.Throws<ArgumentException>(new Action(() => BusConfigCodec.Encode(BusConfig.Empty.With(BusSchedulingMode.Random), IOBusKind.Import)));
        Assert.That(BusConfigCodec.Decode(Text(Items(0, PartitionMode.Blacklist)), IOBusKind.Export).Slots.Single().Fault, Is.EqualTo(BusSlotFault.Mode));
        var random = BusConfigCodec.Encode(BusConfig.Empty.With(BusSchedulingMode.Random), IOBusKind.Export);
        Assert.That(BusConfigCodec.Decode(random, IOBusKind.Export).Scheduling, Is.EqualTo(BusSchedulingMode.Random));
    }

    [Test]
    public void RuleDroppedByTheOldFormat_StillPausesABlacklistAfterMigration()
    {
        var old = LegacyBusText.Import(BusConfig.Of(new[] { Items(0, PartitionMode.Blacklist) })).Split('\t');
        old[^2] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("v1\nbroken"));
        Assert.That(ImportBusConfigCodec.TryDecode(string.Join("\t", old), out var config, out _), Is.True);
        var migrated = Decode(BusConfigCodec.Encode(config, IOBusKind.Import));

        Assert.That((migrated.Slots.Single().Fault, migrated.UnreadCount), Is.EqualTo((BusSlotFault.Rules, 1)));
    }
}
