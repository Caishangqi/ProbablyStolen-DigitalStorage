using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class ExportBusConfigCodecTests
{
    private const string ImportSlotLine = "3\titem:77:2\t5bqX6Z2i\tW\t5\t12ABEF\t-\t5rC05p6c\tdjE=\tdjE=";

    private static BusSlotConfig Slot(int ordinal) => BusSlotConfig.New(ordinal).With(target: BusTargetKey.Item(77, 2), keep: 4,
        itemRules: Enumerable.Range(0, 3).Select(index => PartitionRule.ForSample("r" + index, index, new ItemKey("item" + index))));

    private static BusConfigFailure Failure(string text)
    {
        Assert.That(ExportBusConfigCodec.TryDecode(text, out var config, out var failure, out _), Is.False);
        Assert.That(config.Count, Is.Zero);
        return failure;
    }

    [TestCase(BusSchedulingMode.Default, "D")]
    [TestCase(BusSchedulingMode.RoundRobin, "R")]
    [TestCase(BusSchedulingMode.Random, "X")]
    public void Scheduling_RoundTrips(BusSchedulingMode mode, string code)
    {
        var text = ExportBusConfigCodec.Encode(BusConfig.Of(new[] { Slot(0), Slot(5) }, mode));

        Assert.That(text.Split('\n')[1], Is.EqualTo("S\t" + code));
        Assert.That(ExportBusConfigCodec.TryDecode(text, out var config, out _, out _), Is.True);
        Assert.That(config.Scheduling, Is.EqualTo(mode));
        Assert.That(ExportBusConfigCodec.Encode(config), Is.EqualTo(text));
    }

    [Test]
    public void SlotLines_UseTheSharedLineFormat()
    {
        var text = "e1\nS\tD\n" + ImportSlotLine;

        Assert.That(ExportBusConfigCodec.TryDecode(text, out var config, out _, out _), Is.True);
        Assert.That(config.TryGet(3, out var slot), Is.True);
        Assert.That((slot.Keep, slot.Name, slot.LastPath), Is.EqualTo((5, "水果", "店面")));
        Assert.That(ExportBusConfigCodec.Encode(config), Is.EqualTo(text));
    }

    [Test]
    public void EmptyConfig_HasOnlyTheHeader()
    {
        Assert.That(ExportBusConfigCodec.Encode(BusConfig.Empty), Is.EqualTo("e1\nS\tD"));
    }

    [Test]
    public void DamagedText_IsRefusedWhole()
    {
        Assert.That(Failure("v3\n" + ImportSlotLine), Is.EqualTo(BusConfigFailure.UnknownVersion));
        Assert.That(Failure("e1"), Is.EqualTo(BusConfigFailure.MalformedLine), "missing settings");
        Assert.That(Failure("e1\nS\tQ"), Is.EqualTo(BusConfigFailure.MalformedLine), "unknown scheduling");
        Assert.That(Failure("e1\nS\tD\n" + ImportSlotLine.Replace("\tW\t", "\tB\t")), Is.EqualTo(BusConfigFailure.MalformedLine),
            "export slots are whitelists");
        Assert.That(Failure("e1\nS\tD\n" + ImportSlotLine + "\n" + ImportSlotLine), Is.EqualTo(BusConfigFailure.DuplicateOrdinal));
        Assert.That(Failure("e1\nS\tD\n" + ImportSlotLine.Replace("\tW\t5\t", "\tW\t21\t")), Is.EqualTo(BusConfigFailure.ValueOutOfRange));
        Assert.That(Failure("e1\nS\tD\n0\tbroken"), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Failure(null!), Is.EqualTo(BusConfigFailure.MissingTag));
    }

    [Test]
    public void RulesPastTheList_AreDropped()
    {
        var rules = Enumerable.Range(0, 19).Select(index => PartitionRule.ForSample("r" + index, index, new ItemKey("x" + index)));
        var text = "e1\nS\tD\n0\t-\t-\tW\t0\t4FA3E0\t-\t-\t" +
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(PartitionRuleCodec.Encode(rules))) + "\tdjE=";

        Assert.That(ExportBusConfigCodec.TryDecode(text, out var config, out _, out var dropped), Is.True);
        Assert.That((config.Slots.Single().ItemRules.Count, dropped), Is.EqualTo((18, 1)));
    }

    [Test]
    public void UnreadableAppearance_IsKeptAsWritten()
    {
        var text = "e1\nS\tR\n0\t-\t-\tW\t0\t4FA3E0\tnot-a-picture\t-\tdjE=\tdjE=";

        Assert.That(ExportBusConfigCodec.TryDecode(text, out var config, out _, out _), Is.True);
        Assert.That(config.TryGet(0, out var slot) && slot.HasCustomAppearance && slot.Appearance == null, Is.True);
        Assert.That(ExportBusConfigCodec.Encode(config), Is.EqualTo(text));
    }

    [Test]
    public void BlacklistSlot_CannotBeEncoded()
    {
        Assert.Throws<ArgumentException>(new Action(() =>
            ExportBusConfigCodec.Encode(BusConfig.Of(new[] { BusSlotConfig.New(0).With(mode: PartitionMode.Blacklist) }))));
    }
}
