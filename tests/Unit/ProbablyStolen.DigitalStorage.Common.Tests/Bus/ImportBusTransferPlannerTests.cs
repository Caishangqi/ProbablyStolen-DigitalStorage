using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class ImportBusTransferPlannerTests
{
    private static readonly BusFilter All = new(IOBusKind.Import, BusSlotConfig.New(0), CanonicalAttributeSource.Instance);

    private static readonly Func<string, string?> Eligible = _ => null;

    private static BusCandidate<string> Root(string name, string id, int units, bool identity = true, int? uniqueId = null) =>
        new(name, uniqueId ?? name.GetHashCode(), id, identity ? new ItemKey(id) : null, units);

    private static ImportQuantityInput Floor(int units) => Limits(new BusQuantityPolicyBuilder { SourceFloor = units });

    private static ImportQuantityInput Limits(BusQuantityPolicyBuilder limits, long? network = 0, RestockLatch? latch = null) =>
        new(0, _ => limits.Build(), latch ?? new RestockLatch(), _ => network);

    private static ImportBusPlan<string> Plan(IReadOnlyList<BusCandidate<string>> roots, ImportQuantityInput quantities,
        BusFilter? filter = null, Func<string, string?>? refusal = null) =>
        ImportBusTransferPlanner.Plan(roots, filter ?? All, quantities, refusal ?? Eligible);

    private static string[] Plan(int keep, params BusCandidate<string>[] roots) =>
        Plan(roots, Floor(keep)).Candidates.Select(candidate => candidate.Item).ToArray();

    private static (string, int)[] Units(ImportBusPlan<string> plan) =>
        plan.Candidates.Select(candidate => (candidate.Item, candidate.Units)).ToArray();

    private sealed class BusQuantityPolicyBuilder
    {
        internal int? SourceFloor;
        internal int? TargetCeiling;
        internal int? RestockThreshold;
        internal int? TransferChunk;

        internal BusQuantityPolicy Build() => BusQuantityPolicy.From(new AdvancedLogisticsNode("r",
            Limit(SourceFloor), Limit(TargetCeiling), Limit(RestockThreshold), Limit(TransferChunk)));

        private static QuantityLimit Limit(int? value) => value.HasValue ? QuantityLimit.Of(value.Value) : QuantityLimit.Unset;
    }

    [Test]
    public void EmptyInput_GivesEmptyPlan()
    {
        var plan = Plan(Array.Empty<BusCandidate<string>>(), Floor(0));

        Assert.That(plan.Candidates, Is.Empty);
        Assert.That(plan.RefusedUnits, Is.Zero);
    }

    [Test]
    public void BlacklistedRuinedMachineNeverEntersRefusalOrQuantityPlanning()
    {
        const string machine = "ruined_machine_small";
        var slot = BusSlotConfig.New(0).With(mode: PartitionMode.Blacklist,
            itemRules: new[] { PartitionRule.ForSample("exclude", 0, new ItemKey(machine)) });
        var filter = new BusFilter(IOBusKind.Import, slot, CanonicalAttributeSource.Instance);
        var plan = Plan(new[] { Root("excluded", machine, 45), Root("allowed", "apple", 1) },
            Limits(new BusQuantityPolicyBuilder { TransferChunk = 1 }), filter,
            root => root == "excluded" ? throw new AssertionException("excluded root planned") : null);

        Assert.That(Units(plan), Is.EqualTo(new[] { ("allowed", 1) }));
        Assert.That(plan.RefusedUnits + plan.HeldUnits, Is.Zero);
        Assert.That(plan.ChunkCut, Is.False);
    }

    [Test]
    public void FloorZero_MovesEveryEligibleItemInOrder()
    {
        Assert.That(Plan(0, Root("a", "apple", 1), Root("b", "pear", 3), Root("c", "apple", 2)), Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [Test]
    public void FloorExactlyN_LeavesNUnitsOfEachType()
    {
        Assert.That(Plan(3, Root("a1", "apple", 1), Root("a2", "apple", 1), Root("a3", "apple", 1), Root("a4", "apple", 1), Root("p", "pear", 1)),
            Is.EqualTo(new[] { "a4" }));
    }

    [Test]
    public void FloorMoreThanPresent_MovesNothing()
    {
        Assert.That(Plan(5, Root("a1", "apple", 2), Root("a2", "apple", 2)), Is.Empty);
    }

    [Test]
    public void StackCrossingTheFloor_StaysWhole()
    {
        Assert.That(Plan(3, Root("a1", "apple", 2), Root("a2", "apple", 2), Root("a3", "apple", 2)), Is.EqualTo(new[] { "a3" }));
    }

    [TestCase(5, 9, 4)]
    [TestCase(5, 2, 2)]
    [TestCase(9, 9, 0)]
    public void SplittableStock_LeavesExactFloorAndRespectsLiveRemoval(int keep, int removable, int expected)
    {
        var stock = new BusCandidate<string>("stock", 1, "ore", new ItemKey("ore"), 9, removable, null);

        var plan = Plan(new[] { stock }, Floor(keep));

        Assert.That(plan.Candidates.Sum(candidate => candidate.Units), Is.EqualTo(expected));
    }

    [TestCase(7, 6)]
    [TestCase(4, 4)]
    public void ManagedFloorCountsHeldStockButMovesOnlyLiveRemovableUnits(int removable, int expected)
    {
        var held = new BusCandidate<string>("held", 1, "ore", new ItemKey("ore"), 4, null, 11);
        var stock = new BusCandidate<string>("stock", 2, "ore", new ItemKey("ore"), 7, removable, 11);

        var plan = Plan(new[] { held, stock }, Floor(5), refusal: root => root == "held" ? "locked" : null);

        Assert.That(Units(plan), Is.EqualTo(new[] { ("stock", expected) }));
        Assert.That(plan.RefusedUnits, Is.EqualTo(4));
    }

    [TestCase(9, 1)]
    [TestCase(10, 0)]
    public void SharedStock_UsesBackingCountOnceAndOnlyOffersVisibleUnits(int keep, int expected)
    {
        var first = new BusCandidate<string>("offer", 1, "ore", new ItemKey("ore"), 1, null, 10);
        var second = new BusCandidate<string>("other", 2, "ore", new ItemKey("ore"), 1, null, 10);

        var plan = Plan(new[] { first, second }, Floor(keep));

        Assert.That(plan.Candidates.Sum(candidate => candidate.Units), Is.EqualTo(expected));
        Assert.That(plan.Candidates.Select(candidate => candidate.Item), Does.Not.Contain("other"));
    }

    [Test]
    public void ItemsWithoutIdentityOrFilteredOut_AreSkippedAndDoNotCountTowardTheFloor()
    {
        var applesOnly = new BusFilter(IOBusKind.Import, BusSlotConfig.New(0).With(itemRules: new[] { PartitionRule.ForSample("r", 0, new ItemKey("apple")) }),
            CanonicalAttributeSource.Instance);

        var plan = Plan(new[]
        {
            Root("x", "apple", 1, identity: false),
            Root("p", "pear", 1),
            Root("a1", "apple", 1),
            Root("a2", "apple", 1),
        }, Floor(1), applesOnly);

        Assert.That(plan.Candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { "a2" }));
    }

    [Test]
    public void Refusal_IsAskedOnlyAboutAdmittedItems()
    {
        var applesOnly = new BusFilter(IOBusKind.Import, BusSlotConfig.New(0).With(itemRules: new[] { PartitionRule.ForSample("r", 0, new ItemKey("apple")) }),
            CanonicalAttributeSource.Instance);
        var asked = new List<string>();

        Plan(new[] { Root("x", "apple", 1, identity: false), Root("p", "pear", 1), Root("a", "apple", 1) }, Floor(0), applesOnly,
            item => { asked.Add(item); return null; });

        Assert.That(asked, Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void RefusedItems_AreCountedButNeverPlanned()
    {
        var refusals = new Dictionary<string, string> { ["a"] = "refused_a", ["b"] = "refused_b" };
        var plan = Plan(new[] { Root("a", "apple", 4), Root("b", "pear", 2), Root("c", "plum", 1) }, Floor(0),
            refusal: item => refusals.TryGetValue(item, out var key) ? key : null);

        Assert.That(plan.Candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { "c" }));
        Assert.That((plan.RefusedUnits, plan.FirstRefusalKey), Is.EqualTo((6, "refused_a")));
    }

    [Test]
    public void DuplicateRoots_AreListedOnce()
    {
        Assert.That(Plan(0, Root("a", "apple", 1, uniqueId: 7), Root("b", "apple", 1, uniqueId: 7)), Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void LockedAndPinnedRoots_ReportStuckAndLeaveTheFloorForRemovableItems()
    {
        var refusals = new Dictionary<string, string>
        {
            ["pinned_apple"] = "bus_refuse_pinned",
            ["locked_seed"] = "bus_refuse_locked",
        };
        var plan = Plan(new[]
        {
            Root("pinned_apple", "apple", 1, uniqueId: 1),
            Root("locked_seed", "seed", 2, uniqueId: 2),
            Root("kept_apple", "apple", 1, uniqueId: 3),
            Root("moved_apple", "apple", 1, uniqueId: 4),
        }, Floor(1), refusal: item => refusals.TryGetValue(item, out var key) ? key : null);

        Assert.That(plan.Candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { "moved_apple" }));
        Assert.That(plan.Candidates.Single().SourceFloor, Is.EqualTo(1));
        Assert.That((plan.RefusedUnits, plan.FirstRefusalKey), Is.EqualTo((3, "bus_refuse_pinned")));
    }

    [Test]
    public void Ceiling_CapsTheUnitsByWhatTheNetworkHolds()
    {
        var plan = Plan(new[] { Root("a1", "apple", 2), Root("a2", "apple", 2), Root("a3", "apple", 1) },
            Limits(new BusQuantityPolicyBuilder { TargetCeiling = 10 }, network: 7));

        Assert.That(Units(plan), Is.EqualTo(new[] { ("a1", 2), ("a3", 1) }), "A whole root that would pass the ceiling stays.");
        Assert.That(plan.ChunkCut, Is.False);
    }

    [Test]
    public void NetworkAtItsCeiling_HoldsTheItemsAsStuck()
    {
        var plan = Plan(new[] { Root("a", "apple", 3), Root("p", "pear", 1) },
            new ImportQuantityInput(0, key => key.Identifier == "apple"
                    ? new BusQuantityPolicyBuilder { TargetCeiling = 5 }.Build()
                    : BusQuantityPolicy.Unlimited, new RestockLatch(), _ => 5));

        Assert.That(plan.Candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { "p" }));
        Assert.That((plan.HeldUnits, plan.QuantityReason), Is.EqualTo((3, QuantityPlanner.TargetLevelReason)));
    }

    [Test]
    public void Chunk_CapsOneVisitAndReportsMore()
    {
        var stock = new BusCandidate<string>("stock", 1, "ore", new ItemKey("ore"), 9, 9, null);

        var plan = Plan(new[] { stock }, Limits(new BusQuantityPolicyBuilder { TransferChunk = 4 }));

        Assert.That(Units(plan), Is.EqualTo(new[] { ("stock", 4) }));
        Assert.That(plan.ChunkCut, Is.True);
    }

    [Test]
    public void Chunk_SmallerThanEveryRoot_TakesOneWholeRoot()
    {
        var plan = Plan(new[] { Root("a1", "apple", 5), Root("a2", "apple", 5) },
            Limits(new BusQuantityPolicyBuilder { TransferChunk = 2 }));

        Assert.That(Units(plan), Is.EqualTo(new[] { ("a1", 5) }));
        Assert.That(plan.ChunkCut, Is.True);
    }

    [Test]
    public void ChunkOfZero_StillTakesOneUnitOfASplitRoot()
    {
        var stock = new BusCandidate<string>("stock", 1, "ore", new ItemKey("ore"), 9, 9, 9);

        var plan = Plan(new[] { stock }, Limits(new BusQuantityPolicyBuilder { TransferChunk = 0 }));

        Assert.That(Units(plan), Is.EqualTo(new[] { ("stock", 1) }));
        Assert.That(plan.ChunkCut, Is.True);
    }

    [Test]
    public void ChunkOfZero_LeavesASplitRootAtItsFloor()
    {
        var stock = new BusCandidate<string>("stock", 1, "ore", new ItemKey("ore"), 9, 9, 9);

        var plan = Plan(new[] { stock }, Limits(new BusQuantityPolicyBuilder { SourceFloor = 9, TransferChunk = 0 }));

        Assert.That(plan.Candidates, Is.Empty);
    }

    [Test]
    public void Chunk_FallbackNeverPassesTheCeiling()
    {
        var plan = Plan(new[] { Root("a1", "apple", 5) },
            Limits(new BusQuantityPolicyBuilder { TargetCeiling = 4, TransferChunk = 2 }));

        Assert.That(plan.Candidates, Is.Empty);
        Assert.That(plan.ChunkCut, Is.False);
    }

    [Test]
    public void Chunk_FallbackUsesTheFirstOversizedRootThatFitsTheCeiling()
    {
        var plan = Plan(new[] { Root("a1", "apple", 5), Root("a2", "apple", 3) },
            Limits(new BusQuantityPolicyBuilder { TargetCeiling = 4, TransferChunk = 2 }));

        Assert.That(Units(plan), Is.EqualTo(new[] { ("a2", 3) }));
    }

    [Test]
    public void Restock_WaitsBetweenTheThresholdAndTheCeilingUntilRefilling()
    {
        var latch = new RestockLatch();
        var limits = new BusQuantityPolicyBuilder { TargetCeiling = 6, RestockThreshold = 3 };
        var roots = new[] { Root("a1", "apple", 1, uniqueId: 1), Root("a2", "apple", 1, uniqueId: 2), Root("a3", "apple", 1, uniqueId: 3) };

        Assert.That(Plan(roots, Limits(limits, network: 4, latch)).Candidates, Is.Empty);
        Assert.That(Plan(roots, Limits(limits, network: 2, latch)).Candidates, Has.Count.EqualTo(3));
        Assert.That(latch.IsRestocking(0, "apple"), Is.True, "Three of four missing units were planned.");
        var last = Plan(roots, Limits(limits, network: 5, latch));
        Assert.That(last.Candidates, Has.Count.EqualTo(1));
        Assert.That(latch.IsRestocking(0, "apple"), Is.True, "Planning alone does not end the refill.");
        last.EndRefills(new Dictionary<string, long> { ["apple"] = 1 });
        Assert.That(latch.IsRestocking(0, "apple"), Is.False, "Confirmed units up to the ceiling end it.");
        Assert.That(Plan(roots, Limits(limits, network: 5, latch)).Candidates, Is.Empty);
    }

    [Test]
    public void Policies_AreMergedPerItemId()
    {
        var red = new BusCandidate<string>("red", 1, "apple", ItemKey.Of("apple", "color", "red"), 1);
        var plain = new BusCandidate<string>("plain", 2, "apple", new ItemKey("apple"), 1);
        var quantities = new ImportQuantityInput(0, key => key.Equals(new ItemKey("apple"))
            ? new BusQuantityPolicyBuilder { SourceFloor = 1 }.Build()
            : new BusQuantityPolicyBuilder { TransferChunk = 5 }.Build(), new RestockLatch(), _ => 0);

        var plan = Plan(new[] { red, plain }, quantities);

        Assert.That(plan.Candidates.Select(candidate => (candidate.Item, candidate.SourceFloor)), Is.EqualTo(new[] { ("plain", 1) }));
    }

    [Test]
    public void BlockedPolicy_MovesNothingOfThatId()
    {
        var plan = Plan(new[] { Root("a", "apple", 1), Root("p", "pear", 1) },
            new ImportQuantityInput(0, key => key.Identifier == "apple" ? BusQuantityPolicy.Blocked : BusQuantityPolicy.Unlimited,
                new RestockLatch(), _ => 0));

        Assert.That(plan.Candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { "p" }));
        Assert.That((plan.HeldUnits, plan.QuantityReason), Is.EqualTo((0, QuantityPlanner.BlockedReason)));
    }

    [Test]
    public void UnreadableNetwork_PlansNothing()
    {
        var plan = Plan(new[] { Root("a", "apple", 1) }, Limits(new BusQuantityPolicyBuilder { TargetCeiling = 5 }, network: null));

        Assert.That(plan.Candidates, Is.Empty);
        Assert.That(plan.Unreadable, Is.True);
    }

    [Test]
    public void UnreadableNetwork_HoldsOnlyAdmittedItemsWhoseLimitsReadIt()
    {
        var quantities = new ImportQuantityInput(0, key => key.Identifier == "apple"
            ? new BusQuantityPolicyBuilder { TargetCeiling = 5 }.Build()
            : BusQuantityPolicy.Unlimited, new RestockLatch(), _ => null);

        var plan = Plan(new[] { Root("a", "apple", 2), Root("p", "pear", 7), Root("x", "plum", 9) }, quantities,
            refusal: root => root == "x" ? "locked" : null);

        Assert.That((plan.Unreadable, plan.HeldUnits, plan.RefusedUnits), Is.EqualTo((true, 2, 9)));
    }

    [Test]
    public void EndRefills_CountsOnlyConfirmedUnits()
    {
        var latch = new RestockLatch();
        var roots = Enumerable.Range(1, 10).Select(index => Root("a" + index, "apple", 100, uniqueId: index)).ToArray();
        var plan = Plan(roots, Limits(new BusQuantityPolicyBuilder { TargetCeiling = 999, RestockThreshold = 100 }, network: 50, latch));

        plan.EndRefills(new Dictionary<string, long> { ["apple"] = 64 });
        Assert.That(latch.IsRestocking(0, "apple"), Is.True, "A batch cut short keeps the refill going.");
        plan.EndRefills(new Dictionary<string, long> { ["apple"] = 949 });
        Assert.That(latch.IsRestocking(0, "apple"), Is.False);
    }

    [Test]
    public void UnreadableLevel_LeavesEveryRefillAsItWas()
    {
        var latch = new RestockLatch();
        var quantities = new ImportQuantityInput(0, _ => new BusQuantityPolicyBuilder { TargetCeiling = 10, RestockThreshold = 5 }.Build(),
            latch, itemId => itemId == "apple" ? 0 : null);

        var plan = Plan(new[] { Root("a", "apple", 1), Root("p", "pear", 1) }, quantities);

        Assert.That(plan.Unreadable, Is.True);
        Assert.That(latch.IsRestocking(0, "apple"), Is.False);
    }
}
