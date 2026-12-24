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

    private static AdvancedLogisticsNode NodeOf(AdvancedLogisticsConfig config, string id) => config.Nodes.Single(node => node.RuleId == id);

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

        Assert.That(text, Is.EqualTo("bus_limits\nYQ==\titem.limits\t1\t0\t-\t?\t999\nYg==\titem.limits\t1\t-\t6\t-\t-"));
        Assert.That(read, Is.EqualTo(config));
        Assert.That(AdvancedLogisticsCodec.Encode(read), Is.EqualTo(text));
        Assert.That(AdvancedLogisticsCodec.DecodePrevious("v1\nrule\tYQ==\t0\t-\t?\t999\nrule\tYg==\t-\t6\t-\t-"), Is.EqualTo(config));
    }

    [Test]
    public void Codec_FluidLimitsKeepTheirVolumesAndUnits()
    {
        var node = AdvancedLogisticsNode.ForFluid("a", QuantityLimit.OfVolume(1_500_000), restockThreshold: QuantityLimit.Pending)
            .With(QuantityKind.SourceFloor, FluidVolumeUnit.Litre).With(QuantityKind.RestockThreshold, FluidVolumeUnit.Microlitre);
        var text = AdvancedLogisticsCodec.Encode(AdvancedLogisticsConfig.Of(new[] { node }));

        Assert.That(text, Is.EqualTo("bus_limits\nYQ==\tfluid.limits\t1\t1500000\t-\t?\tl,ml,ul"));
        Assert.That(NodeOf(AdvancedLogisticsCodec.Decode(text), "a"), Is.EqualTo(node));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => new AdvancedLogisticsNode("a", QuantityLimit.OfVolume(1000))));
    }

    [Test]
    public void Codec_NoTextOrNoLimitsIsEmpty()
    {
        Assert.That(AdvancedLogisticsCodec.Encode(AdvancedLogisticsConfig.Of(new[] { Node("a") })), Is.EqualTo("bus_limits"));
        foreach (var text in new[] { null, "", "bus_limits" })
            Assert.That(AdvancedLogisticsCodec.Decode(text), Is.EqualTo(AdvancedLogisticsConfig.Empty));
        Assert.That(AdvancedLogisticsCodec.DecodePrevious("v1"), Is.EqualTo(AdvancedLogisticsConfig.Empty));
    }

    [TestCase("item.limits\t1\t1\t-\t-")]
    [TestCase("item.limits\t2\t1\t-\t-\t-")]
    [TestCase("item.limits\t1\t01\t-\t-\t-")]
    [TestCase("item.limits\t1\t1000\t-\t-\t-")]
    [TestCase("item.limits\t1\t-\t-\t-\t-")]
    [TestCase("fluid.limits\t1\t1\t-\t-")]
    [TestCase("fluid.limits\t1\t1\t-\t-\tpint")]
    [TestCase("fluid.limits\t1\t1\t-\t-\tl")]
    [TestCase("fluid.limits\t1\t1\t-\t-\tl,ml,pint")]
    [TestCase("gas.limits\t1\t1\t-\t-\t-")]
    public void Codec_DamagedRecordBlocksOnlyItsRule(string record)
    {
        var text = "bus_limits\nYQ==\t" + record + "\nYg==\titem.limits\t1\t-\t6\t-\t-";
        var read = AdvancedLogisticsCodec.Decode(text);
        var source = BusQuantityPolicySource.Of(read);

        Assert.That((read.IsUnread("a"), read.IsUnread("b"), read.IsUnread("c")), Is.EqualTo((true, false, false)));
        Assert.That(source.PolicyOf("a").IsBlocked, Is.True);
        Assert.That(source.PolicyOf("b").TargetCeiling, Is.EqualTo(6));
        Assert.That(source.PolicyOf("c").IsBlocked, Is.False);
        Assert.That(AdvancedLogisticsCodec.Encode(read), Does.Contain("YQ==\t" + record), "kept as it was saved");
        Assert.That(read.Reset("a", new[] { "a", "b", "c" }).IsUnread("a"), Is.False);
        Assert.That(read.With(Node("a", ceiling: 1)).IsUnread("a"), Is.False);
        Assert.That(read.CopyRules(new[] { ("a", "d") }).IsUnread("d"), Is.True);
        Assert.That(read.Retain(id => id != "a").IsUnread("a"), Is.False);
    }

    [Test]
    public void Codec_RepeatedRuleOrLineWithoutARuleBlocksWhatItCouldConcern()
    {
        var repeated = AdvancedLogisticsCodec.Decode("bus_limits\nYQ==\titem.limits\t1\t1\t-\t-\t-\nYQ==\titem.limits\t1\t2\t-\t-\t-");
        Assert.That((repeated.IsUnread("a"), repeated.IsUnread("b")), Is.EqualTo((true, false)));

        var lost = AdvancedLogisticsCodec.DecodePrevious("v1\nrule\t!!\t1\t-\t-\t-\nrule\tYg==\t-\t6\t-\t-");
        Assert.That((lost.IsUnread("a"), lost.IsUnread("b")), Is.EqualTo((true, false)));

        var reset = AdvancedLogisticsCodec.Decode(AdvancedLogisticsCodec.Encode(lost.Reset("a", new[] { "a", "b", "c" })));
        Assert.That((reset.IsUnread("a"), reset.IsUnread("b"), reset.IsUnread("c")), Is.EqualTo((false, false, true)));
        Assert.That(reset.Reset("c", new[] { "a", "b", "c" }).IsUnread("c"), Is.False);
    }

    [Test]
    public void CopyRules_OfContradictoryLimitsStaysBlockedAfterSaving()
    {
        var repeated = AdvancedLogisticsCodec.Decode("bus_limits\nYQ==\titem.limits\t1\t1\t-\t-\t-\nYQ==\titem.limits\t1\t2\t-\t-\t-");

        var copied = repeated.CopyRules(new[] { ("a", "b") });
        var read = AdvancedLogisticsCodec.Decode(AdvancedLogisticsCodec.Encode(copied));

        Assert.That(read, Is.EqualTo(copied));
        Assert.That(read.IsUnread("b"), Is.True);
    }

    [Test]
    public void Config_NodeWithoutLimitsRemovesTheRule()
    {
        var config = AdvancedLogisticsConfig.Empty.With(Node("a", ceiling: 2));

        Assert.That(config.Count, Is.EqualTo(1));
        Assert.That(config.With(Node("a")).Count, Is.EqualTo(0));
        Assert.That(config.Retain(id => id != "a").Count, Is.EqualTo(0));
        Assert.That(NodeOf(config, "a").ForRule("b").Get(QuantityKind.TargetCeiling).Value, Is.EqualTo(2));
    }

    [Test]
    public void CopyRules_GivesEachCopyItsSourceLimitsAndKeepsLimitsACopyHas()
    {
        var config = AdvancedLogisticsConfig.Of(new[] { Node("a", ceiling: 2), Node("c", ceiling: 7) });

        var copied = config.CopyRules(new[] { ("a", "b"), ("a", "c"), ("missing", "d") });

        Assert.That(copied.Nodes.Select(node => node.RuleId), Is.EqualTo(new[] { "a", "b", "c" }));
        Assert.That(NodeOf(copied, "b").Get(QuantityKind.TargetCeiling).Value, Is.EqualTo(2));
        Assert.That(NodeOf(copied, "c").Get(QuantityKind.TargetCeiling).Value, Is.EqualTo(7));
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
