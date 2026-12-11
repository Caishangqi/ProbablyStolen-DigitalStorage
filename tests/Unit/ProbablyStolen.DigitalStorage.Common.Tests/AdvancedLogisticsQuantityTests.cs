using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class AdvancedLogisticsQuantityTests
{
    private static AdvancedLogisticsNode Node(string id, int? floor = null, int? ceiling = null, int? threshold = null, int? chunk = null) =>
        new(id, Limit(floor), Limit(ceiling), Limit(threshold), Limit(chunk));

    private static QuantityLimit Limit(int? value) => value.HasValue ? QuantityLimit.Of(value.Value) : QuantityLimit.Unset;

    private static BusQuantityPolicy Policy(int? floor = null, int? ceiling = null, int? threshold = null, int? chunk = null) =>
        BusQuantityPolicy.From(Node("r", floor, ceiling, threshold, chunk));

    [TestCase("0", 0)]
    [TestCase("999", 999)]
    [TestCase(" 7 ", 7)]
    public void Limit_ParsesWholeNumbersInRange(string text, int expected)
    {
        Assert.That(QuantityLimit.TryParse(text, out var limit), Is.True);
        Assert.That(limit.Value, Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("1000")]
    [TestCase("-1")]
    [TestCase("1.5")]
    [TestCase("abc")]
    public void Limit_RejectsOtherText(string? text) => Assert.That(QuantityLimit.TryParse(text, out _), Is.False);

    [Test]
    public void Limit_PendingIsNotZero()
    {
        Assert.That(QuantityLimit.Pending.IsSet, Is.True);
        Assert.That(QuantityLimit.Pending.Value, Is.Null);
        Assert.That(QuantityLimit.Pending, Is.Not.EqualTo(QuantityLimit.Of(0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => QuantityLimit.Of(1000)));
    }

    [Test]
    public void Codec_RoundTripsAndOrdersByRule()
    {
        var config = AdvancedLogisticsConfig.Of(new[]
        {
            Node("b", ceiling: 6),
            new AdvancedLogisticsNode("a", QuantityLimit.Of(0), QuantityLimit.Unset, QuantityLimit.Pending, QuantityLimit.Of(999)),
        });

        var text = AdvancedLogisticsCodec.Encode(config);
        var read = AdvancedLogisticsCodec.Decode(text);

        Assert.That(text, Is.EqualTo("v1\nrule\tYQ==\t0\t-\t?\t999\nrule\tYg==\t-\t6\t-\t-"));
        Assert.That(read.Status, Is.EqualTo(AdvancedLogisticsReadStatus.Ok));
        Assert.That(read.Config, Is.EqualTo(config));
        Assert.That(AdvancedLogisticsCodec.Encode(read.Config!), Is.EqualTo(text));
    }

    [Test]
    public void Codec_EmptyConfigRemovesTheTagAndMissingTextIsNoLimits()
    {
        Assert.That(AdvancedLogisticsCodec.Encode(AdvancedLogisticsConfig.Of(new[] { Node("a") })), Is.Null);
        Assert.That(AdvancedLogisticsCodec.Decode(null).Status, Is.EqualTo(AdvancedLogisticsReadStatus.Missing));
        Assert.That(AdvancedLogisticsCodec.Decode("").Config, Is.EqualTo(AdvancedLogisticsConfig.Empty));
    }

    [TestCase("v2\nrule\tYQ==\t1\t-\t-\t-", "unknown_version")]
    [TestCase("v1", "no_rules")]
    [TestCase("v1\nrule\tYQ==\t1\t-\t-", "malformed_line")]
    [TestCase("v1\nitem\tYQ==\t1\t-\t-\t-", "malformed_line")]
    [TestCase("v1\nrule\t!!\t1\t-\t-\t-", "malformed_line")]
    [TestCase("v1\nrule\tYQ==\t01\t-\t-\t-", "bad_limit")]
    [TestCase("v1\nrule\tYQ==\t1000\t-\t-\t-", "bad_limit")]
    [TestCase("v1\nrule\tYQ==\t-\t-\t-\t-", "empty_node")]
    [TestCase("v1\nrule\tYQ==\t1\t-\t-\t-\nrule\tYQ==\t2\t-\t-\t-", "duplicate_rule")]
    [TestCase("v1\nrule\tYg==\t1\t-\t-\t-\nrule\tYQ==\t2\t-\t-\t-", "unordered_rules")]
    public void Codec_RefusesDamagedText(string text, string reason)
    {
        var read = AdvancedLogisticsCodec.Decode(text);

        Assert.That(read.Status, Is.EqualTo(AdvancedLogisticsReadStatus.Unreadable));
        Assert.That(read.Config, Is.Null);
        Assert.That(read.Reason, Is.EqualTo(reason));
    }

    [Test]
    public void Config_NodeWithoutLimitsRemovesTheRule()
    {
        var config = AdvancedLogisticsConfig.Empty.With(Node("a", ceiling: 2));

        Assert.That(config.Count, Is.EqualTo(1));
        Assert.That(config.With(Node("a")).Count, Is.EqualTo(0));
        Assert.That(config.Retain(id => id != "a").Count, Is.EqualTo(0));
        Assert.That(config.NodeOf("a").ForRule("b").Get(QuantityKind.TargetCeiling).Value, Is.EqualTo(2));
    }

    [Test]
    public void CopyRules_GivesEachCopyItsSourceLimitsAndKeepsLimitsACopyHas()
    {
        var config = AdvancedLogisticsConfig.Of(new[] { Node("a", ceiling: 2), Node("c", ceiling: 7) });

        var copied = config.CopyRules(new[] { ("a", "b"), ("a", "c"), ("missing", "d") });

        Assert.That(copied.Nodes.Select(node => node.RuleId), Is.EqualTo(new[] { "a", "b", "c" }));
        Assert.That(copied.NodeOf("b").Get(QuantityKind.TargetCeiling).Value, Is.EqualTo(2));
        Assert.That(copied.NodeOf("c").Get(QuantityKind.TargetCeiling).Value, Is.EqualTo(7));
        Assert.That(config.Count, Is.EqualTo(2), "the source configuration does not change");
    }

    [Test]
    public void Validator_ReportsPendingAndThresholdAboveCeiling()
    {
        var pending = new AdvancedLogisticsNode("a", targetCeiling: QuantityLimit.Pending);
        var above = Node("a", ceiling: 3, threshold: 4);

        Assert.That(QuantityValidator.Validate(pending), Is.EqualTo(QuantityIssue.Pending));
        Assert.That(QuantityValidator.Validate(above), Is.EqualTo(QuantityIssue.RestockAboveCeiling));
        Assert.That(QuantityValidator.Validate(Node("a", ceiling: 3, threshold: 3)), Is.EqualTo(QuantityIssue.None));
        Assert.That(QuantityValidator.Concerns(QuantityIssue.RestockAboveCeiling, QuantityKind.SourceFloor, above), Is.False);
        Assert.That(BusQuantityPolicy.From(pending).IsBlocked, Is.True);
        Assert.That(BusQuantityPolicy.From(above).IsBlocked, Is.True);
    }

    [Test]
    public void Intersect_TakesTheStricterLimitsInEitherOrder()
    {
        var first = Policy(floor: 2, ceiling: 10, chunk: 5);
        var second = Policy(floor: 4, ceiling: 6, threshold: 3);
        var expected = Policy(floor: 4, ceiling: 6, threshold: 3, chunk: 5);

        Assert.That(first.Intersect(second), Is.EqualTo(expected));
        Assert.That(second.Intersect(first), Is.EqualTo(expected));
        Assert.That(first.Intersect(BusQuantityPolicy.Blocked).IsBlocked, Is.True);
        Assert.That(BusQuantityPolicy.Unlimited.Intersect(first), Is.EqualTo(first));
    }

    [Test]
    public void Source_UnreadableBlocksEveryRuleAndMissingNodeIsUnlimited()
    {
        var source = BusQuantityPolicySource.Of(AdvancedLogisticsConfig.Empty.With(Node("a", ceiling: 2)));

        Assert.That(source.PolicyOf("a").TargetCeiling, Is.EqualTo(2));
        Assert.That(source.PolicyOf("b").IsUnlimited, Is.True);
        Assert.That(BusQuantityPolicySource.Unreadable.PolicyOf("b").IsBlocked, Is.True);
    }

    [TestCase(0, 6)]
    [TestCase(5, 1)]
    [TestCase(6, 0)]
    [TestCase(9, 0)]
    public void Ceiling_FillsUpToItself(long target, long expected)
    {
        var plan = QuantityPlanner.Plan(Policy(ceiling: 6), null, target, false);

        Assert.That(plan.Allowed, Is.EqualTo(expected));
        Assert.That(plan.Stop, Is.EqualTo(expected == 0 ? QuantityStop.TargetLevel : QuantityStop.None));
    }

    [Test]
    public void Threshold_StartsBelowItAndStopsAtTheCeiling()
    {
        var policy = Policy(ceiling: 10, threshold: 4);

        var idle = QuantityPlanner.Plan(policy, null, 6, false);
        var start = QuantityPlanner.Plan(policy, null, 3, false);
        var carryOn = QuantityPlanner.Plan(policy, null, 6, start.Restocking);
        var full = QuantityPlanner.Plan(policy, null, 10, carryOn.Restocking);

        Assert.That((idle.Allowed, idle.Restocking), Is.EqualTo((0L, false)));
        Assert.That((start.Allowed, start.Restocking), Is.EqualTo((7L, true)));
        Assert.That((carryOn.Allowed, carryOn.Restocking), Is.EqualTo((4L, true)));
        Assert.That((full.Allowed, full.Restocking), Is.EqualTo((0L, false)));
    }

    [Test]
    public void Threshold_AloneFillsUpToItself()
    {
        Assert.That(QuantityPlanner.Plan(Policy(threshold: 5), null, 2, false).Allowed, Is.EqualTo(3));
        Assert.That(QuantityPlanner.Plan(Policy(threshold: 5), null, 5, true).Allowed, Is.EqualTo(0));
    }

    [Test]
    public void MergedThresholdAboveCeilingStartsAtTheCeiling()
    {
        var merged = Policy(threshold: 8).Intersect(Policy(ceiling: 5));

        Assert.That(QuantityPlanner.Plan(merged, null, 4, false).Allowed, Is.EqualTo(1));
        Assert.That(QuantityPlanner.Plan(merged, null, 5, false).Allowed, Is.EqualTo(0));
    }

    [Test]
    public void SourceFloorChunkAndBlockedLimitTheVisit()
    {
        Assert.That(QuantityPlanner.Plan(Policy(floor: 3), 10, 0, false).Allowed, Is.EqualTo(7));
        Assert.That(QuantityPlanner.Plan(Policy(floor: 3), 3, 0, false).Stop, Is.EqualTo(QuantityStop.SourceFloor));
        Assert.That(QuantityPlanner.Plan(Policy(floor: 3), null, 0, false).Allowed, Is.EqualTo(long.MaxValue));
        Assert.That(QuantityPlanner.Plan(Policy(chunk: 1, ceiling: 6), 50, 0, false).Allowed, Is.EqualTo(1));
        Assert.That(QuantityPlanner.Plan(BusQuantityPolicy.Blocked, 10, 0, false).Stop, Is.EqualTo(QuantityStop.Blocked));
        Assert.That(QuantityPlanner.Plan(Policy(chunk: 0), 10, 0, false).Allowed, Is.EqualTo(0));
    }

    [Test]
    public void Restock_ObservedCeilingClearsTheLatchEvenAtTheSourceFloor()
    {
        var policy = Policy(floor: 3, ceiling: 8, threshold: 4);

        var atCeiling = QuantityPlanner.Plan(policy, 3, 8, restocking: true);
        var belowCeiling = QuantityPlanner.Plan(policy, 10, 6, atCeiling.Restocking);

        Assert.That((atCeiling.Stop, atCeiling.Restocking), Is.EqualTo((QuantityStop.TargetLevel, false)));
        Assert.That(belowCeiling.Allowed, Is.Zero);
    }

    [Test]
    public void Latch_RemembersPerSlotAndItem()
    {
        var latch = new RestockLatch();
        latch.Set(1, "item.a", true);

        Assert.That(latch.IsRestocking(1, "item.a"), Is.True);
        Assert.That(latch.IsRestocking(2, "item.a"), Is.False);
        latch.Clear();
        Assert.That(latch.IsRestocking(1, "item.a"), Is.False);
    }
}
