using System;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class ImportBusConfigCodecTests
{
    private static PartitionRule ItemRule(int slot, string id = "apple") => PartitionRule.ForSample($"r{slot}", slot, new ItemKey(id));

    private static PartitionRule StolenRule(int slot) =>
        new($"g{slot}", slot, "偷来的", null, new[] { new PartitionCondition(PartitionFieldRegistry.Stolen, PartitionOperator.Is) });

    private static BusSlotConfig FullSlot(int ordinal, BusTargetKey? target = null) => new(
        ordinal,
        target ?? BusTargetKey.Item(77, 2),
        "店面 / 背包 / 第 1 页",
        PartitionMode.Blacklist, new BusSlotColor(0x12, 0xAB, 0xEF), null, "水果 🍎\t名",
        Enumerable.Range(0, 18).Select(slot => ItemRule(slot, "item" + slot)), new[] { StolenRule(0), StolenRule(1) });

    private static BusConfig Decode(string text)
    {
        Assert.That(ImportBusConfigCodec.TryDecode(text, out var config, out var failure, out _), Is.True, failure.ToString());
        return config;
    }

    [Test]
    public void SavedV4Text_DecodesAndEncodesToTheSameBytes()
    {
        const string saved = "v4\n3\titem:77:2\t5bqX6Z2i\tB\t12ABEF\t-\t5rC05p6c\tdjE=\tdjE=\n9\t-\t-\tW\t4FA3E0\t-\t-\tdjE=\tdjE=";

        var config = Decode(saved);

        Assert.That(config.Slots.Select(slot => slot.Ordinal), Is.EqualTo(new[] { 3, 9 }));
        Assert.That(config.Scheduling, Is.EqualTo(BusSchedulingMode.Default));
        Assert.That(ImportBusConfigCodec.Encode(config), Is.EqualTo(saved));
    }

    [Test]
    public void SavedV3Text_DropsTheKeepFieldAndWritesV4()
    {
        const string saved = "v3\n3\titem:77:2\t5bqX6Z2i\tB\t5\t12ABEF\t-\t5rC05p6c\tdjE=\tdjE=\n9\t-\t-\tW\t0\t4FA3E0\t-\t-\tdjE=\tdjE=";

        Assert.That(ImportBusConfigCodec.Encode(Decode(saved)), Is.EqualTo(
            "v4\n3\titem:77:2\t5bqX6Z2i\tB\t12ABEF\t-\t5rC05p6c\tdjE=\tdjE=\n9\t-\t-\tW\t4FA3E0\t-\t-\tdjE=\tdjE="));
    }

    [TestCase("21", BusConfigFailure.ValueOutOfRange)]
    [TestCase("x", BusConfigFailure.MalformedLine)]
    [TestCase("05", BusConfigFailure.MalformedLine)]
    public void SavedV3Text_StillChecksTheKeepField(string keep, BusConfigFailure expected)
    {
        Assert.That(Fail($"v3\n0\t-\t-\tW\t{keep}\t4FA3E0\t-\t-\tdjE=\tdjE="), Is.EqualTo(expected));
    }

    [Test]
    public void EmptyConfig_RoundTrips()
    {
        Assert.That(ImportBusConfigCodec.Encode(BusConfig.Empty), Is.EqualTo("v4"));
        Assert.That(Decode("v4").Count, Is.Zero);
    }

    [Test]
    public void FullConfig_RoundTripsWithAllFiveTargetKindsAndRules()
    {
        var config = BusConfig.Of(new[]
        {
            BusSlotConfig.New(3),
            FullSlot(10, BusTargetKey.Store(StoreGrid.Hidden)),
            FullSlot(20, BusTargetKey.Fixture(-101, 0)),
            FullSlot(47, BusTargetKey.Item(77, 2)),
            FullSlot(52, BusTargetKey.NamedInventory("yexiaoyang.InteriorExpansion.CommandResources.Intake")),
            FullSlot(60, BusTargetKey.SessionInventory("0123456789abcdef", 9)),
        });

        var text = ImportBusConfigCodec.Encode(config);
        var decoded = Decode(text);

        Assert.That(ImportBusConfigCodec.Encode(decoded), Is.EqualTo(text));
        Assert.That(decoded.Slots.Select(slot => slot.Ordinal), Is.EqualTo(new[] { 3, 10, 20, 47, 52, 60 }));
        Assert.That(decoded.TryGet(10, out var storeSlot) && storeSlot.Target == BusTargetKey.Store(StoreGrid.Hidden), Is.True);
        Assert.That(decoded.TryGet(20, out var fixtureSlot) && fixtureSlot.Target == BusTargetKey.Fixture(-101, 0), Is.True);
        Assert.That(decoded.TryGet(47, out var slot), Is.True);
        Assert.That(slot.Name, Is.EqualTo("水果 🍎\t名"));
        Assert.That(slot.Target, Is.EqualTo(BusTargetKey.Item(77, 2)));
        Assert.That(slot.ItemRules, Has.Count.EqualTo(18));
        Assert.That(slot.GlobalRules.Select(rule => rule.Name), Is.EqualTo(new[] { "偷来的", "偷来的" }));
        Assert.That((slot.Mode, slot.Color), Is.EqualTo((PartitionMode.Blacklist, new BusSlotColor(0x12, 0xAB, 0xEF))));
        Assert.That(decoded.TryGet(52, out var namedSlot) &&
                    namedSlot.Target == BusTargetKey.NamedInventory("yexiaoyang.InteriorExpansion.CommandResources.Intake"), Is.True);
        Assert.That(decoded.TryGet(60, out var sessionSlot) &&
                    sessionSlot.Target == BusTargetKey.SessionInventory("0123456789abcdef", 9), Is.True);
    }

    [TestCase("v1")]
    [TestCase("v2")]
    public void TryDecode_LegacyHeaderWithCurrentBody_RejectsLegacyFormat(string header)
    {
        var current = ImportBusConfigCodec.Encode(BusConfig.Of(new[] { FullSlot(0) }));

        Assert.That(Fail(header + current.Substring(2)), Is.EqualTo(BusConfigFailure.UnknownVersion));
    }

    [Test]
    public void DamagedSnapshot_IsOpaqueAcrossUnrelatedEditAndCanBeReplacedOrCleared()
    {
        var original = ImportBusConfigCodec.Encode(BusConfig.Of(new[] { FullSlot(0) })).Split('\n');
        var decoded = Decode(Replace(original, 1, 5, "broken picture"));
        Assert.That(decoded.TryGet(0, out var slot), Is.True);
        Assert.That(slot.HasCustomAppearance, Is.True);
        Assert.That(slot.Appearance, Is.Null);
        Assert.That(ImportBusConfigCodec.Encode(decoded.With(slot.With(clearName: true))).Split('\t')[5], Is.EqualTo("broken picture"));
        Assert.That(ImportBusConfigCodec.Encode(decoded.With(slot.With(clearAppearance: true))).Split('\t')[5], Is.EqualTo("-"));
        var layer = new BusAppearanceLayer(new BusSpriteReference(BusSpriteKind.Atlas, "items", "apple"), 0, 0, 16, 16,
            0, false, false, 1, 1, 1, 1);
        var replacement = BusSlotAppearance.Create(new[] { layer })!;
        Assert.That(ImportBusConfigCodec.Encode(decoded.With(slot.With(appearance: replacement))).Split('\t')[5], Is.EqualTo(replacement.Field));
    }

    [Test]
    public void NewSlot_HasNoTargetEmptyListsAndDefaults()
    {
        var decoded = Decode(ImportBusConfigCodec.Encode(BusConfig.Of(new[] { BusSlotConfig.New(0) })));

        Assert.That(decoded.TryGet(0, out var slot), Is.True);
        Assert.That((slot.Target, slot.LastPath, slot.Appearance, slot.Name), Is.EqualTo(((BusTargetKey?)null, (string?)null, (BusSlotAppearance?)null, (string?)null)));
        Assert.That(slot.ItemRules, Is.Empty);
        Assert.That(slot.GlobalRules, Is.Empty);
        Assert.That(slot.Color, Is.EqualTo(BusSlotColor.Default));
    }

    [TestCase(null, BusConfigFailure.MissingTag)]
    [TestCase("", BusConfigFailure.UnknownVersion)]
    [TestCase("v1", BusConfigFailure.UnknownVersion)]
    [TestCase("v2", BusConfigFailure.UnknownVersion)]
    [TestCase("v3\n", BusConfigFailure.MalformedLine)]
    [TestCase("v4\n", BusConfigFailure.MalformedLine)]
    public void UnreadableText_FailsAsAWhole(string? text, BusConfigFailure expected)
    {
        Assert.That(ImportBusConfigCodec.TryDecode(text, out var config, out var failure, out _), Is.False);
        Assert.That(failure, Is.EqualTo(expected));
        Assert.That(config.Count, Is.Zero);
    }

    [Test]
    public void DamagedField_RejectsEveryLine()
    {
        var good = ImportBusConfigCodec.Encode(BusConfig.Of(new[] { BusSlotConfig.New(0), BusSlotConfig.New(1) }));
        var lines = good.Split('\n');

        Assert.That(Fail(Replace(lines, 2, 0, "01")), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 0, "-1")), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 1, "store:front")), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 2, "%%%")), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 3, "X")), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 4, "12ab34")), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 1, "0")), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(good + "\textra"), Is.EqualTo(BusConfigFailure.MalformedLine));
        Assert.That(Fail(lines[0] + "\n" + lines[1] + "\n" + lines[1]), Is.EqualTo(BusConfigFailure.DuplicateOrdinal));
    }

    [Test]
    public void TooManyOrMisplacedRules_AreDroppedOrNumberedAgain()
    {
        var line = ImportBusConfigCodec.Encode(BusConfig.Of(new[] { BusSlotConfig.New(0) })).Split('\n');
        var nineteen = PartitionRuleCodec.Encode(Enumerable.Range(0, 19).Select(slot => ItemRule(slot)));
        var outside = PartitionRuleCodec.Encode(new[] { ItemRule(18) });
        var duplicate = PartitionRuleCodec.Encode(new[] { ItemRule(3), ItemRule(3).With(ruleId: "other") });

        Assert.That(Kept(Replace(line, 1, 7, B64(nineteen))), Is.EqualTo((18, 1)));
        Assert.That(Kept(Replace(line, 1, 7, B64(outside))), Is.EqualTo((0, 1)));
        Assert.That(Kept(Replace(line, 1, 7, B64(duplicate))), Is.EqualTo((1, 1)));
        var global = Decode(Replace(line, 1, 8, B64(PartitionRuleCodec.Encode(new[] { StolenRule(1) })))).Slots.Single();
        Assert.That(global.GlobalRules.Single().Slot, Is.Zero);

        static (int Kept, int Dropped) Kept(string text)
        {
            Assert.That(ImportBusConfigCodec.TryDecode(text, out var config, out _, out var dropped), Is.True);
            return (config.Slots.Single().ItemRules.Count, dropped);
        }
    }

    [Test]
    public void SlotConfig_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusSlotConfig.New(-1)));
        Assert.Throws<ArgumentException>(new Action(() => BusConfig.Of(new[] { BusSlotConfig.New(1), BusSlotConfig.New(1) })));
    }

    [Test]
    public void With_ReplacesOnlyNamedFields()
    {
        var slot = FullSlot(5);

        var cleared = slot.With(clearTarget: true, clearName: true);

        Assert.That((cleared.Target, cleared.Name), Is.EqualTo(((BusTargetKey?)null, (string?)null)));
        Assert.That(cleared.ItemRules, Is.EqualTo(slot.ItemRules));
        Assert.That(cleared.LastPath, Is.EqualTo(slot.LastPath));
        Assert.That(BusConfig.Of(new[] { slot }).Without(5).Count, Is.Zero);
    }

    [Test]
    public void UnusableRules_AreDroppedAndTheGlobalRulesNumberedAgain()
    {
        var lines = ImportBusConfigCodec.Encode(BusConfig.Of(new[] { FullSlot(0) })).Split('\n');
        var fields = lines[1].Split('\t');
        var globals = Encoding.UTF8.GetString(Convert.FromBase64String(fields[8])).Split('\n');
        globals[1] = "broken";
        fields[7] = B64("v9");
        fields[8] = B64(string.Join("\n", globals));
        lines[1] = string.Join("\t", fields);

        Assert.That(ImportBusConfigCodec.TryDecode(string.Join("\n", lines), out var config, out _, out var dropped), Is.True);

        var slot = config.Slots.Single();
        Assert.That(dropped, Is.EqualTo(2), "The unknown item rule list counts once and the broken global rule once.");
        Assert.That(slot.ItemRules, Is.Empty);
        Assert.That(slot.GlobalRules.Select(rule => (rule.RuleId, rule.Slot)), Is.EqualTo(new[] { ("g1", 0) }));
        Assert.That(slot.Name, Is.EqualTo("水果 🍎\t名"), "The rest of the slot is kept.");
    }

    private static BusConfigFailure Fail(string text)
    {
        Assert.That(ImportBusConfigCodec.TryDecode(text, out _, out var failure, out _), Is.False);
        return failure;
    }

    private static string Replace(string[] lines, int line, int field, string value)
    {
        var copy = (string[])lines.Clone();
        var fields = copy[line].Split('\t');
        fields[field] = value;
        copy[line] = string.Join("\t", fields);
        return string.Join("\n", copy);
    }

    private static string B64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
}
