using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class PartitionTagValueTests
{
    private const string Field = "tag:CONTENT";

    [TestCase("\t+0012 ", 12L)]
    [TestCase("-0", 0L)]
    [TestCase("-9223372036854775808", long.MinValue)]
    [TestCase("+9223372036854775807", long.MaxValue)]
    public void TryParseNumber_AcceptsSignedAsciiInt64(string text, long expected)
    {
        Assert.That(PartitionValue.TryParseNumber(text, out var value), Is.True);
        Assert.That(value, Is.EqualTo(expected));
    }

    [TestCase("")]
    [TestCase("+")]
    [TestCase("1\0")]
    [TestCase("１")]
    [TestCase("−4")]
    [TestCase("1,000")]
    [TestCase("1 2")]
    [TestCase("1.0")]
    [TestCase("1e2")]
    [TestCase("9223372036854775808")]
    [TestCase("-9223372036854775809")]
    public void TryParseNumber_RejectsMalformedAndOutOfRangeInput(string text) =>
        Assert.That(PartitionValue.TryParseNumber(text, out _), Is.False);

    [TestCase("CONTENT", true, null, -42, "-42", -42L)]
    [TestCase("CONTENT", true, "0012", 0, "0012", 12L)]
    [TestCase("CONTENT", true, "0012", 3, "0012 / 3", null)]
    [TestCase("CONTENT", true, "mixed", 3, "mixed / 3", null)]
    [TestCase("CONTENT", true, null, 0, "on", null)]
    [TestCase("CURRENT_PART_CAFFEINE", true, null, 0, "on", 0L)]
    [TestCase("CURRENT_PART_DREAM_CAP_MUSH", true, null, 0, "on", 0L)]
    [TestCase("CURRENT_PART_CAFFEINE", false, null, 4, "off", null)]
    public void Read_ProjectsNumericAndExactTextWithoutChangingIdentity(string key, bool enabled, string? raw, int native,
        string legacy, long? number)
    {
        var item = Item(new CanonicalIdentityTag(key, enabled: enabled, valueString: raw, valueInt: native));
        var field = PartitionFieldRegistry.TagField(key);
        var before = item.CopyCanonicalState();

        var attributes = CanonicalAttributeSource.Instance.Read(item);
        var value = attributes.Get(field);
        var textRule = new PartitionCondition(field, PartitionOperator.Is, PartitionValue.Of(legacy));

        Assert.That((value.Text, value.TagNumber), Is.EqualTo((legacy, number)));
        Assert.That(textRule.Evaluate(value), Is.EqualTo(PartitionMatch.Match));
        Assert.That(item.CopyCanonicalState(), Is.EqualTo(before));
        Assert.That((item.ReadSummary()!.Tags[key].ValueString, item.ReadSummary()!.Tags[key].ValueInt), Is.EqualTo((raw, native)));
    }

    [TestCase(PartitionOperator.Eq, 12, null)]
    [TestCase(PartitionOperator.Ne, 0, null)]
    [TestCase(PartitionOperator.Gt, 11, null)]
    [TestCase(PartitionOperator.Ge, 12, null)]
    [TestCase(PartitionOperator.Lt, 13, null)]
    [TestCase(PartitionOperator.Le, 12, null)]
    [TestCase(PartitionOperator.Range, 10, 12)]
    public void Evaluate_NumericOperatorsRequireAnEnabledNumericProjection(PartitionOperator op, int target, int? upper)
    {
        var condition = new PartitionCondition(Field, op, PartitionValue.Of(target), upper.HasValue ? PartitionValue.Of(upper.Value) : null);
        var source = CanonicalAttributeSource.Instance;
        var candidates = new[]
        {
            Item(),
            Item(new CanonicalIdentityTag("CONTENT", valueString: "0012", valueInt: 12)),
            Item(new CanonicalIdentityTag("CONTENT", enabled: true, valueString: "none")),
            Item(new CanonicalIdentityTag("CONTENT", enabled: true, valueString: "mixed", valueInt: 12)),
            Item(new CanonicalIdentityTag("CONTENT", enabled: true))
        };

        Assert.That(condition.Validate(), Is.Null);
        Assert.That(condition.Evaluate(source.Read(Item(new CanonicalIdentityTag("CONTENT", enabled: true, valueString: "0012"))).Get(Field)),
            Is.EqualTo(PartitionMatch.Match));
        Assert.That(candidates.Select(item => condition.Evaluate(source.Read(item).Get(Field))), Is.All.EqualTo(PartitionMatch.NoMatch));
        Assert.That(condition.Evaluate(ItemAttributeSet.Unreadable.Get(Field)), Is.EqualTo(PartitionMatch.Unknown));
        Assert.That(condition.Evaluate(source.Read(new ItemKey("legacy")).Get(Field)), Is.EqualTo(PartitionMatch.Unknown));
    }

    [Test]
    public void Codec_RoundTripsExistingTextAndNumericTagConditionsWithTheirOriginalCodes()
    {
        const string fixture = "v1\ncg==\t0\t-\t-\tdGFnOkNPTlRFTlQ=|0|tMDAxMg==|,dGFnOkNPTlRFTlQ=|10|n-12|n12";
        var rules = PartitionRuleCodec.DecodeReadable(fixture, out var dropped);
        var value = CanonicalAttributeSource.Instance.Read(Item(new CanonicalIdentityTag("CONTENT", enabled: true, valueInt: 12)));

        Assert.That(dropped, Is.Zero);
        Assert.That(rules.Single().Conditions[0], Is.EqualTo(new PartitionCondition(Field, PartitionOperator.Is, PartitionValue.Of("0012"))));
        Assert.That(rules.Single().Conditions[1], Is.EqualTo(new PartitionCondition(Field, PartitionOperator.Range,
            PartitionValue.Of(-12), PartitionValue.Of(12))));
        Assert.That(rules.Single().Evaluate(value), Is.EqualTo(PartitionMatch.NoMatch), "Legacy text equality stays exact.");
        Assert.That(PartitionRuleCodec.Encode(rules), Is.EqualTo(fixture));
        Assert.That(new PartitionCondition(Field, PartitionOperator.Is, PartitionValue.Of(12)).Validate(), Is.EqualTo(PartitionIssue.InvalidValue));
        Assert.That(new PartitionCondition(Field, PartitionOperator.Eq, PartitionValue.Of("12")).Validate(), Is.EqualTo(PartitionIssue.InvalidValue));
        Assert.That(new PartitionCondition(Field, PartitionOperator.Contains, PartitionValue.Of("12")).Validate(),
            Is.EqualTo(PartitionIssue.UnsupportedOperator));
    }

    [Test]
    public void Lint_AnalyzesTextAndNumericConstraintsIndependently()
    {
        var text = new PartitionCondition(Field, PartitionOperator.Is, PartitionValue.Of("0012"));
        var positive = new PartitionCondition(Field, PartitionOperator.Gt, PartitionValue.Of(0));
        var nonpositive = new PartitionCondition(Field, PartitionOperator.Le, PartitionValue.Of(0));
        var otherText = new PartitionCondition(Field, PartitionOperator.IsNot, PartitionValue.Of("0012"));
        var rules = new[]
        {
            new PartitionRule("mixed", 0, null, null, new[] { text, positive }),
            new PartitionRule("numeric", 1, null, null, new[] { text, positive, nonpositive }),
            new PartitionRule("text", 2, null, null, new[] { text, positive, otherText })
        };

        Assert.That(PartitionLint.Check(rules).Select(warning => warning.RuleId), Is.EquivalentTo(new[] { "numeric", "text" }));
    }

    private static ItemKey Item(params CanonicalIdentityTag[] tags) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(
        "bottle", Array.Empty<string>(), tags, Array.Empty<CanonicalIdentityFeature>()));
}
