using System;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Items;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusFilterTests
{
    private static readonly ItemKey Apple = new("apple");
    private static readonly ItemKey Pear = new("pear");
    private static readonly ItemKey Plum = new("plum");

    private static PartitionRule ItemRule(ItemKey key) => PartitionRule.ForSample("i", 0, key);

    // A global rule has no sample; this one is written as a plain field condition.
    private static PartitionRule GlobalRule(ItemKey key) =>
        new("g", 0, null, null, new[] { new PartitionCondition(PartitionFieldRegistry.Item, PartitionOperator.Is, PartitionValue.Of(key.Identifier)) });

    private static BusFilter Filter(PartitionMode mode, PartitionRule[] items, PartitionRule[] globals) =>
        Filter(IOBusKind.Import, mode, items, globals);

    private static BusFilter Filter(IOBusKind kind, PartitionMode mode, PartitionRule[] items, PartitionRule[] globals) =>
        new(kind, BusSlotConfig.New(0).With(mode: mode, itemRules: items, globalRules: globals), CanonicalAttributeSource.Instance);

    // A plain id records only its identifier, so whether the item is stolen is unknown.
    private static PartitionRule UnknownRule() =>
        new("u", 0, null, null, new[] { new PartitionCondition(PartitionFieldRegistry.Stolen, PartitionOperator.Is) });

    [TestCase(PartitionMode.Whitelist)]
    [TestCase(PartitionMode.Blacklist)]
    public void NoRules_MoveEverythingInEitherMode(PartitionMode mode)
    {
        var filter = Filter(mode, Array.Empty<PartitionRule>(), Array.Empty<PartitionRule>());

        Assert.That(filter.IsEmpty, Is.True);
        Assert.That(filter.AdmitsEverything, Is.True);
        Assert.That(filter.Admits(Apple), Is.True);
    }

    [TestCase(PartitionMode.Whitelist)]
    [TestCase(PartitionMode.Blacklist)]
    public void Export_NoRules_SendsNothingInEitherMode(PartitionMode mode)
    {
        var filter = Filter(IOBusKind.Export, mode, Array.Empty<PartitionRule>(), Array.Empty<PartitionRule>());

        Assert.That(filter.IsEmpty, Is.True);
        Assert.That(filter.AdmitsEverything, Is.False);
        Assert.That(filter.Admits(Apple), Is.False);
    }

    [TestCase(PartitionMode.Whitelist)]
    [TestCase(PartitionMode.Blacklist)]
    public void Export_IgnoresModeAndSendsOnlyListedItems(PartitionMode mode)
    {
        var filter = Filter(IOBusKind.Export, mode, new[] { ItemRule(Apple) }, new[] { GlobalRule(Pear) });

        Assert.That((filter.Admits(Apple), filter.Admits(Pear), filter.Admits(Plum)), Is.EqualTo((true, true, false)));
        Assert.That(filter.ItemRules, Has.Count.EqualTo(1));
        Assert.That(filter.GlobalRules, Has.Count.EqualTo(1));
    }

    [TestCase(IOBusKind.Import, PartitionMode.Whitelist)]
    [TestCase(IOBusKind.Import, PartitionMode.Blacklist)]
    [TestCase(IOBusKind.Export, PartitionMode.Whitelist)]
    public void UnknownResult_IsNeverMoved(IOBusKind kind, PartitionMode mode)
    {
        var filter = Filter(kind, mode, Array.Empty<PartitionRule>(), new[] { UnknownRule() });

        Assert.That(filter.Admits(Apple), Is.False);
    }

    [Test]
    public void Whitelist_MovesOnlyMatchedItems()
    {
        Assert.That(Filter(PartitionMode.Whitelist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Apple), Is.True);
        Assert.That(Filter(PartitionMode.Whitelist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Pear), Is.False);
        Assert.That(Filter(PartitionMode.Whitelist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Pear), Is.True);
        Assert.That(Filter(PartitionMode.Whitelist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Apple), Is.False);
    }

    [Test]
    public void Blacklist_MovesOnlyUnmatchedItems()
    {
        Assert.That(Filter(PartitionMode.Blacklist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Apple), Is.False);
        Assert.That(Filter(PartitionMode.Blacklist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Pear), Is.True);
        Assert.That(Filter(PartitionMode.Blacklist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Pear), Is.False);
        Assert.That(Filter(PartitionMode.Blacklist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Apple), Is.True);
    }

    [Test]
    public void ReloadingAppearance_PreservesExactDisplayKeyAndIdentifierRuleMatching()
    {
        var sample = CanonicalApple("red");
        var other = CanonicalApple("green");
        var picture = BusSlotAppearance.Create(new[]
        {
            new BusAppearanceLayer(new BusSpriteReference(BusSpriteKind.Atlas, "fruit", "apple"), 0, 0, 16, 16,
                0, true, false, 1, 1, 1, 1)
        })!;
        var config = BusConfig.Of(new[] { BusSlotConfig.New(0).With(appearance: picture, itemRules: new[] { ItemRule(sample) }) });

        Assert.That(ImportBusConfigCodec.TryDecode(ImportBusConfigCodec.Encode(config), out var loaded, out _, out _), Is.True);
        Assert.That(loaded.TryGet(0, out var slot), Is.True);
        Assert.That(slot.ItemRules[0].DisplayKey, Is.EqualTo(sample));
        var filter = new BusFilter(IOBusKind.Import, slot, CanonicalAttributeSource.Instance);
        Assert.That(filter.Admits(sample), Is.True);
        Assert.That(filter.Admits(other), Is.True);
        Assert.That(filter.Admits(Pear), Is.False);
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void RulePicture_RoundTripsAndMatchesById(IOBusKind kind)
    {
        var id = new ItemKey("sample");
        var sprite = new BusSpriteReference(BusSpriteKind.Atlas, "items", "base");
        var layer = new BusAppearanceLayer(sprite, 0, 0, 16, 16, 90, true, false, 1, 1, 1, 1);
        var fallback = BusSlotAppearance.FromBaseSprite(sprite)!;
        var layered = BusSlotAppearance.Create(new[] { layer }, sprite)!;
        var items = new[]
        {
            PartitionRule.ForSample("a", 0, id, fallback), ItemRule(Apple).With(slot: 1),
            PartitionRule.ForSample("b", 2, id, layered)
        };
        var config = BusConfig.Of(new[] { BusSlotConfig.New(0).With(itemRules: items) });
        var import = kind == IOBusKind.Import;
        var text = import ? ImportBusConfigCodec.Encode(config) : ExportBusConfigCodec.Encode(config);
        var success = import ? ImportBusConfigCodec.TryDecode(text, out var loaded, out _, out _) : ExportBusConfigCodec.TryDecode(text, out loaded, out _, out _);
        Assert.That(success, Is.True);
        Assert.That(loaded.TryGet(0, out var slot), Is.True);
        Assert.That(slot.ItemRules.Select(rule => rule.Icon?.Field), Is.EqualTo(new[] { fallback.Field, null, layered.Field }));
        var filter = new BusFilter(kind, slot, CanonicalAttributeSource.Instance);
        Assert.That(filter.Admits(ItemKey.Of(id.Identifier, "session", "1")), Is.True);
        Assert.That(filter.Admits(Pear), Is.False);
        Assert.That(import ? ImportBusConfigCodec.Encode(loaded) : ExportBusConfigCodec.Encode(loaded), Is.EqualTo(text));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void LiteralUnknownRule_DoesNotMatchItemsWithoutAnIdentifier(IOBusKind kind)
    {
        var first = FallbackItemKey.Create(null, "1");
        var second = FallbackItemKey.Create(" ", "2");
        var literal = FallbackItemKey.Create("unknown", "3");
        var filter = Filter(kind, PartitionMode.Whitelist, new[] { ItemRule(literal) }, Array.Empty<PartitionRule>());

        Assert.That(first, Is.Not.EqualTo(second));
        Assert.That(FallbackItemKey.HasIdentifier(first), Is.False);
        Assert.That(FallbackItemKey.HasIdentifier(second), Is.False);
        Assert.That(FallbackItemKey.HasIdentifier(literal), Is.True);
        Assert.That(filter.Admits(first), Is.False);
        Assert.That(filter.Admits(second), Is.False);
        Assert.That(filter.Admits(literal), Is.True);
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void UnverifiedKey_IsSharedPerIdentifierAndMatchesByIdentifierOnly(IOBusKind kind)
    {
        var first = FallbackItemKey.CreateUnverified("evidence_box");
        var second = FallbackItemKey.CreateUnverified("evidence_box");
        var alone = FallbackItemKey.Create("evidence_box", "1");
        var byItem = Filter(kind, PartitionMode.Whitelist, new[] { ItemRule(new ItemKey("evidence_box")) },
            Array.Empty<PartitionRule>());

        Assert.That(second, Is.EqualTo(first));
        Assert.That(first, Is.Not.EqualTo(alone));
        Assert.That(first, Is.Not.EqualTo(new ItemKey("evidence_box")));
        Assert.That(FallbackItemKey.IsUnverified(first), Is.True);
        Assert.That(FallbackItemKey.IsUnverified(alone), Is.False);
        Assert.That(FallbackItemKey.IsUnverified(new ItemKey("evidence_box")), Is.False);
        Assert.That(FallbackItemKey.HasIdentifier(first), Is.True);
        Assert.That(CanonicalAttributeSource.Instance.Read(first).Get(PartitionFieldRegistry.Item).Text,
            Is.EqualTo("evidence_box"));
        Assert.That(byItem.Admits(first), Is.EqualTo(byItem.Admits(alone)), "Merged and lone fallbacks follow the same rules.");
    }

    [Test]
    public void BusOnlyPicture_DoesNotExtendTheCellOrConnectionFormats()
    {
        var icon = BusSlotAppearance.FromBaseSprite(new BusSpriteReference(BusSpriteKind.Atlas, "items", "apple"))!;
        var rules = new[] { PartitionRule.ForSample("r", 0, Apple, icon) };
        var text = PartitionRuleCodec.EncodeBus(rules);

        Assert.That(PartitionRuleCodec.DecodeReadable(text, out var dropped), Is.Empty);
        Assert.That(dropped, Is.EqualTo(1));
        Assert.Throws<ArgumentException>(new Action(() => PartitionRuleCodec.Encode(rules)));
        Assert.That(BusSlotAppearance.Decode(icon.Field), Is.Null);
        Assert.That(BusSlotAppearance.Decode(icon.Field, allowBaseOnly: true)!.Layers, Is.Empty);
    }

    [Test]
    public void DamagedRulePicture_DropsOnlyThatRule()
    {
        var ruleText = PartitionRuleCodec.Encode(new[] { ItemRule(Apple) });
        var invalidIcon = "v2" + ruleText.Substring(2) + "\tbroken";
        var oversizedIcon = "v2" + ruleText.Substring(2) + "\t" + new string('A', PartitionRule.MaximumIconFieldLength + 1);
        foreach (var invalid in new[] { invalidIcon, oversizedIcon })
        {
            var rules = Convert.ToBase64String(Encoding.UTF8.GetBytes(invalid));
            var row = $"0\t-\t-\tW\t4FA3E0\t-\t-\t{rules}\tdjE=";
            var previousExportRow = $"0\t-\t-\tW\t0\t4FA3E0\t-\t-\t{rules}\tdjE=";
            Assert.That(ImportBusConfigCodec.TryDecode("v5\nS\tD\n" + row, out var imported, out _, out var importDropped), Is.True);
            Assert.That(ExportBusConfigCodec.TryDecode("e1\nS\tD\n" + previousExportRow, out var exported, out _, out var exportDropped), Is.True);
            Assert.That((importDropped, exportDropped), Is.EqualTo((1, 1)));
            Assert.That(imported.Slots.Single().ItemRules, Is.Empty);
            Assert.That(exported.Slots.Single().ItemRules, Is.Empty);
        }
    }

    private static ItemKey CanonicalApple(string sprite) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(
        "apple", Array.Empty<string>(), Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>(),
        spriteAtlasPath: "fruit", spritePath: sprite));

    [Test]
    public void ItemAndGlobalRules_CombineWithOr()
    {
        var white = Filter(PartitionMode.Whitelist, new[] { ItemRule(Apple) }, new[] { GlobalRule(Pear) });
        var black = Filter(PartitionMode.Blacklist, new[] { ItemRule(Apple) }, new[] { GlobalRule(Pear) });

        Assert.That((white.Admits(Apple), white.Admits(Pear), white.Admits(Plum)), Is.EqualTo((true, true, false)));
        Assert.That((black.Admits(Apple), black.Admits(Pear), black.Admits(Plum)), Is.EqualTo((false, false, true)));
    }
}
