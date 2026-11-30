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

    private static ImportBusSlotConfig FullSlot(int ordinal, BusTargetKey? target = null) => new(
        ordinal,
        target ?? BusTargetKey.Item(77, 2),
        "店面 / 背包 / 第 1 页",
        PartitionMode.Blacklist, 20, new BusSlotColor(0x12, 0xAB, 0xEF), null, "水果 🍎\t名",
        Enumerable.Range(0, 18).Select(slot => ItemRule(slot, "item" + slot)), new[] { StolenRule(0), StolenRule(1) });

    private static ImportBusConfig Decode(string text)
    {
        Assert.That(ImportBusConfigCodec.TryDecode(text, out var config, out var failure), Is.True, failure.ToString());
        return config;
    }

    [Test]
    public void EmptyConfig_RoundTrips()
    {
        Assert.That(ImportBusConfigCodec.Encode(ImportBusConfig.Empty), Is.EqualTo("v3"));
        Assert.That(Decode("v3").Count, Is.Zero);
    }

    [Test]
    public void FullConfig_RoundTripsWithAllFiveTargetKindsAndRules()
    {
        var config = ImportBusConfig.Of(new[]
        {
            ImportBusSlotConfig.New(3),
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
        Assert.That((slot.Mode, slot.Keep, slot.Color), Is.EqualTo((PartitionMode.Blacklist, 20, new BusSlotColor(0x12, 0xAB, 0xEF))));
        Assert.That(decoded.TryGet(52, out var namedSlot) &&
                    namedSlot.Target == BusTargetKey.NamedInventory("yexiaoyang.InteriorExpansion.CommandResources.Intake"), Is.True);
        Assert.That(decoded.TryGet(60, out var sessionSlot) &&
                    sessionSlot.Target == BusTargetKey.SessionInventory("0123456789abcdef", 9), Is.True);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void LegacyConfig_DropsOnlyIcons(int schema)
    {
        var expected = ImportBusConfigCodec.Encode(ImportBusConfig.Of(new[]
        {
            FullSlot(2, BusTargetKey.Store(StoreGrid.Main)),
            FullSlot(5, BusTargetKey.Item(88, 1)),
            FullSlot(7, schema == 1 ? BusTargetKey.Store(StoreGrid.Showcase) : BusTargetKey.NamedInventory("mod.grid")),
        }));
        var lines = expected.Split('\n');
        lines[0] = $"v{schema}";
        for (var index = 1; index < lines.Length; index++)
            lines = Replace(lines, index, 6, B64("old-icon")).Split('\n');

        Assert.That(ImportBusConfigCodec.TryProjectLegacy(schema, string.Join("\n", lines), out var projected, out var failure),
            Is.True, failure.ToString());
        Assert.That(ImportBusConfigCodec.Encode(projected), Is.EqualTo(expected));
    }

    [TestCase("fixture:-101:0")]
    [TestCase("store:hidden")]
    [TestCase("item:-2:0")]
    [TestCase("item:2:-1")]
    public void LegacyV1_RejectsUnsupportedTargets(string key)
    {
        var lines = ImportBusConfigCodec.Encode(ImportBusConfig.Of(new[] { FullSlot(0) })).Split('\n');
        lines[0] = "v1";
        Assert.That(ImportBusConfigCodec.TryProjectLegacy(1, Replace(lines, 1, 1, key), out _, out var failure), Is.False);
        Assert.That(failure, Is.EqualTo(ImportBusConfigFailure.MalformedLine));
    }

    [Test]
    public void DamagedSnapshot_IsOpaqueAcrossUnrelatedEditAndCanBeReplacedOrCleared()
    {
        var original = ImportBusConfigCodec.Encode(ImportBusConfig.Of(new[] { FullSlot(0) })).Split('\n');
        var decoded = Decode(Replace(original, 1, 6, "broken picture"));
        Assert.That(decoded.TryGet(0, out var slot), Is.True);
        Assert.That(slot.HasCustomAppearance, Is.True);
        Assert.That(slot.Appearance, Is.Null);
        Assert.That(ImportBusConfigCodec.Encode(decoded.With(slot.With(keep: 5))).Split('\t')[6], Is.EqualTo("broken picture"));
        Assert.That(ImportBusConfigCodec.Encode(decoded.With(slot.With(clearAppearance: true))).Split('\t')[6], Is.EqualTo("-"));
        var layer = new BusAppearanceLayer(new BusSpriteReference(BusSpriteKind.Atlas, "items", "apple"), 0, 0, 16, 16,
            0, false, false, 1, 1, 1, 1);
        var replacement = BusSlotAppearance.Create(new[] { layer })!;
        Assert.That(ImportBusConfigCodec.Encode(decoded.With(slot.With(appearance: replacement))).Split('\t')[6], Is.EqualTo(replacement.Field));
    }

    [Test]
    public void NewSlot_HasNoTargetEmptyListsAndDefaults()
    {
        var decoded = Decode(ImportBusConfigCodec.Encode(ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(0) })));

        Assert.That(decoded.TryGet(0, out var slot), Is.True);
        Assert.That((slot.Target, slot.LastPath, slot.Appearance, slot.Name), Is.EqualTo(((BusTargetKey?)null, (string?)null, (BusSlotAppearance?)null, (string?)null)));
        Assert.That(slot.ItemRules, Is.Empty);
        Assert.That(slot.GlobalRules, Is.Empty);
        Assert.That(slot.Color, Is.EqualTo(BusSlotColor.Default));
    }

    [TestCase(null, ImportBusConfigFailure.MissingTag)]
    [TestCase("", ImportBusConfigFailure.UnknownVersion)]
    [TestCase("v1", ImportBusConfigFailure.UnknownVersion)]
    [TestCase("v2", ImportBusConfigFailure.UnknownVersion)]
    [TestCase("v3\n", ImportBusConfigFailure.MalformedLine)]
    public void UnreadableText_FailsAsAWhole(string? text, ImportBusConfigFailure expected)
    {
        Assert.That(ImportBusConfigCodec.TryDecode(text, out var config, out var failure), Is.False);
        Assert.That(failure, Is.EqualTo(expected));
        Assert.That(config.Count, Is.Zero);
    }

    [Test]
    public void DamagedField_RejectsEveryLine()
    {
        var good = ImportBusConfigCodec.Encode(ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(0), ImportBusSlotConfig.New(1) }));
        var lines = good.Split('\n');

        Assert.That(Fail(Replace(lines, 2, 0, "01")), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 0, "-1")), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 1, "store:front")), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 2, "%%%")), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 3, "X")), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 4, "21")), Is.EqualTo(ImportBusConfigFailure.ValueOutOfRange));
        Assert.That(Fail(Replace(lines, 2, 5, "12ab34")), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(Replace(lines, 2, 8, B64("v9"))), Is.EqualTo(ImportBusConfigFailure.InvalidRules));
        Assert.That(Fail(Replace(lines, 2, 1, "0")), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(good + "\textra"), Is.EqualTo(ImportBusConfigFailure.MalformedLine));
        Assert.That(Fail(lines[0] + "\n" + lines[1] + "\n" + lines[1]), Is.EqualTo(ImportBusConfigFailure.DuplicateOrdinal));
    }

    [Test]
    public void TooManyOrMisplacedItemRules_AreOutOfRange()
    {
        var line = ImportBusConfigCodec.Encode(ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(0) })).Split('\n');
        var nineteen = PartitionRuleCodec.Encode(Enumerable.Range(0, 19).Select(slot => ItemRule(slot)));
        var outside = PartitionRuleCodec.Encode(new[] { ItemRule(18) });
        var duplicate = PartitionRuleCodec.Encode(new[] { ItemRule(3), ItemRule(3).With(ruleId: "other") });

        Assert.That(Fail(Replace(line, 1, 8, B64(nineteen))), Is.EqualTo(ImportBusConfigFailure.ValueOutOfRange));
        Assert.That(Fail(Replace(line, 1, 8, B64(outside))), Is.EqualTo(ImportBusConfigFailure.ValueOutOfRange));
        Assert.That(Fail(Replace(line, 1, 8, B64(duplicate))), Is.EqualTo(ImportBusConfigFailure.ValueOutOfRange));
        Assert.That(Fail(Replace(line, 1, 9, B64(PartitionRuleCodec.Encode(new[] { StolenRule(1) })))), Is.EqualTo(ImportBusConfigFailure.ValueOutOfRange));
    }

    [Test]
    public void SlotConfig_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => ImportBusSlotConfig.New(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => ImportBusSlotConfig.New(0).With(keep: 21)));
        Assert.Throws<ArgumentException>(new Action(() => ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(1), ImportBusSlotConfig.New(1) })));
    }

    [Test]
    public void With_ReplacesOnlyNamedFields()
    {
        var slot = FullSlot(5);

        var cleared = slot.With(clearTarget: true, clearName: true);

        Assert.That((cleared.Target, cleared.Name), Is.EqualTo(((BusTargetKey?)null, (string?)null)));
        Assert.That(cleared.ItemRules, Is.EqualTo(slot.ItemRules));
        Assert.That(cleared.LastPath, Is.EqualTo(slot.LastPath));
        Assert.That(ImportBusConfig.Of(new[] { slot }).Without(5).Count, Is.Zero);
    }

    private static ImportBusConfigFailure Fail(string text)
    {
        Assert.That(ImportBusConfigCodec.TryDecode(text, out _, out var failure), Is.False);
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
