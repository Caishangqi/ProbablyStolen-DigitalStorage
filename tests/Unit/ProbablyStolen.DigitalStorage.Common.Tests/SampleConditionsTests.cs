using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class SampleConditionsTests
{
    private static ItemKey Fruit(string sprite, bool stolen = false, int heat = 0) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(
        "nutrifruit", new[] { "TYPE_FOOD" },
        stolen
            ? new[] { new CanonicalIdentityTag("STOLEN_TAG", enabled: true), new CanonicalIdentityTag("STOLEN_VALUE_INT", enabled: true, valueInt: heat) }
            : new[] { new CanonicalIdentityTag("RIPE", enabled: true, valueString: "late") },
        Array.Empty<CanonicalIdentityFeature>(), spriteAtlasPath: "Items/items_hydroponic_plant", spritePath: sprite));

    [Test]
    public void TagCondition_IsKnownAbsentOnRecordedIdentities()
    {
        var tagged = Fruit("nutrifruit");
        var ripe = new PartitionCondition(PartitionFieldRegistry.TagField("RIPE"), PartitionOperator.Is, PartitionValue.Of("late"));

        var rule = new PartitionRule("r", 0, null, tagged, new[] { ripe });
        Assert.That(rule.Evaluate(CanonicalAttributeSource.Instance.Read(tagged)), Is.EqualTo(PartitionMatch.Match));
        Assert.That(rule.Evaluate(CanonicalAttributeSource.Instance.Read(Fruit("nutrifruit", stolen: true))), Is.EqualTo(PartitionMatch.NoMatch));
        Assert.That(CanonicalAttributeSource.Instance.Read(Fruit("nutrifruit", stolen: true)).Get("tag:RIPE").Text,
            Is.EqualTo(PartitionTagValue.Default));
        Assert.That(rule.Evaluate(CanonicalAttributeSource.Instance.Read(new ItemKey("nutrifruit"))), Is.EqualTo(PartitionMatch.Unknown));
    }

    [Test]
    public void For_SuggestsWhatPlayersTellItemsApartBy()
    {
        var conditions = SampleConditions.For(Fruit("nutrifruit_s", stolen: true, heat: 40), CanonicalAttributeSource.Instance);
        var suggested = conditions.Where(entry => entry.Suggested).Select(entry => entry.Condition.FieldId).ToArray();
        var optional = conditions.Where(entry => !entry.Suggested).Select(entry => entry.Condition.FieldId).ToArray();

        Assert.That(suggested, Is.EqualTo(new[] { "item", "legality", "stolen" }));
        Assert.That(optional, Is.EquivalentTo(new[] { "heat", "type", "tag:STOLEN_TAG", "tag:STOLEN_VALUE_INT" }));
        Assert.That(conditions.Single(entry => entry.Condition.FieldId == "heat").Condition.Target!.Number, Is.EqualTo(40));
        Assert.That(conditions.All(entry => entry.Condition.Validate() == null), Is.True);
    }

    [Test]
    public void For_NotStolenSample_RequiresNotStolen()
    {
        var stolen = SampleConditions.For(Fruit("nutrifruit"), CanonicalAttributeSource.Instance)
            .Single(entry => entry.Condition.FieldId == PartitionFieldRegistry.Stolen).Condition;

        Assert.That(stolen.Operator, Is.EqualTo(PartitionOperator.IsNot));
    }

    [Test]
    public void LegacySample_OffersOnlyItsIdentifier()
    {
        var conditions = SampleConditions.For(new ItemKey("nutrifruit"), CanonicalAttributeSource.Instance);

        Assert.That(conditions.Select(entry => entry.Condition.FieldId), Is.EqualTo(new[] { "item" }));
    }

    [Test]
    public void DetailedRule_MatchesOnlyTheSamplesKind()
    {
        var sample = Fruit("nutrifruit_l", stolen: true, heat: 10);
        var rule = new PartitionRule("r", 2, null, sample, SampleConditions.Suggested(sample, CanonicalAttributeSource.Instance));

        Assert.That(rule.Validate(), Is.Null);
        Assert.That(rule.DisplayKey, Is.EqualTo(sample));
        Assert.That(rule.Evaluate(CanonicalAttributeSource.Instance.Read(Fruit("nutrifruit_l", stolen: true, heat: 90))),
            Is.EqualTo(PartitionMatch.Match), "Heat is not suggested, so other heat values still match.");
        Assert.That(rule.Evaluate(CanonicalAttributeSource.Instance.Read(Fruit("nutrifruit_s", stolen: true, heat: 10))),
            Is.EqualTo(PartitionMatch.Match), "The sprite is not part of the match.");
        Assert.That(rule.Evaluate(CanonicalAttributeSource.Instance.Read(Fruit("nutrifruit_l"))), Is.EqualTo(PartitionMatch.NoMatch));
    }

    [Test]
    public void NewFields_RoundTripThroughTheRuleText()
    {
        var sample = Fruit("nutrifruit_l");
        var rule = new PartitionRule("r", 0, null, sample,
            SampleConditions.For(sample, CanonicalAttributeSource.Instance).Select(entry => entry.Condition));

        var decoded = PartitionRuleCodec.DecodeReadable(PartitionRuleCodec.Encode(new[] { rule }), out var dropped);
        Assert.That(dropped, Is.Zero);
        Assert.That(decoded[0].Conditions, Is.EqualTo(rule.Conditions));
        Assert.That(PartitionRuleCodec.Encode(new[] { rule }), Does.StartWith("v1\n"));
    }
}
