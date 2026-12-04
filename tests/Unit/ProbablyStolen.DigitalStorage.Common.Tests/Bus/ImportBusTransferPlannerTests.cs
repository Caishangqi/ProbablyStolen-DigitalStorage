using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class ImportBusTransferPlannerTests
{
    private static readonly BusFilter All = new(IOBusKind.Import, BusSlotConfig.New(0), CanonicalAttributeSource.Instance);

    private static readonly Func<string, string?> Eligible = _ => null;

    private static BusCandidate<string> Root(string name, string id, int units, bool identity = true, int? uniqueId = null) =>
        new(name, uniqueId ?? name.GetHashCode(), id, identity ? new ItemKey(id) : null, units);

    private static string[] Plan(int keep, params BusCandidate<string>[] roots) =>
        ImportBusTransferPlanner.Plan(roots, All, keep, Eligible).Candidates.ToArray();

    [Test]
    public void EmptyInput_GivesEmptyPlan()
    {
        var plan = ImportBusTransferPlanner.Plan(Array.Empty<BusCandidate<string>>(), All, 0, Eligible);

        Assert.That(plan.Candidates, Is.Empty);
        Assert.That(plan.RefusedUnits, Is.Zero);
    }

    [Test]
    public void KeepZero_MovesEveryEligibleItemInOrder()
    {
        Assert.That(Plan(0, Root("a", "apple", 1), Root("b", "pear", 3), Root("c", "apple", 2)), Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [Test]
    public void KeepExactlyN_LeavesNUnitsOfEachType()
    {
        Assert.That(Plan(3, Root("a1", "apple", 1), Root("a2", "apple", 1), Root("a3", "apple", 1), Root("a4", "apple", 1), Root("p", "pear", 1)),
            Is.EqualTo(new[] { "a4" }));
    }

    [Test]
    public void KeepMoreThanPresent_MovesNothing()
    {
        Assert.That(Plan(5, Root("a1", "apple", 2), Root("a2", "apple", 2)), Is.Empty);
    }

    [Test]
    public void StackCrossingTheKeepAmount_StaysWhole()
    {
        Assert.That(Plan(3, Root("a1", "apple", 2), Root("a2", "apple", 2), Root("a3", "apple", 2)), Is.EqualTo(new[] { "a3" }));
    }

    [TestCase(5, 9, 4)]
    [TestCase(5, 2, 2)]
    [TestCase(9, 9, 0)]
    public void SplittableStock_LeavesExactKeepAndRespectsLiveRemoval(int keep, int removable, int expected)
    {
        var stock = new BusCandidate<string>("stock", 1, "ore", new ItemKey("ore"), 9, removable, null);

        var plan = ImportBusTransferPlanner.PlanQuantities(new[] { stock }, All, keep, Eligible);

        Assert.That(plan.Candidates.Sum(candidate => candidate.Units), Is.EqualTo(expected));
    }

    [TestCase(7, 6)]
    [TestCase(4, 4)]
    public void ManagedKeepCountsHeldStockButMovesOnlyLiveRemovableUnits(int removable, int expected)
    {
        var held = new BusCandidate<string>("held", 1, "ore", new ItemKey("ore"), 4, null, 11);
        var stock = new BusCandidate<string>("stock", 2, "ore", new ItemKey("ore"), 7, removable, 11);

        var plan = ImportBusTransferPlanner.PlanQuantities(new[] { held, stock }, All, 5,
            root => root == "held" ? "locked" : null);

        Assert.That(plan.Candidates, Is.EqualTo(new[] { ("stock", expected) }));
        Assert.That(plan.RefusedUnits, Is.EqualTo(4));
    }

    [TestCase(9, 1)]
    [TestCase(10, 0)]
    public void SharedStock_UsesBackingCountOnceAndOnlyOffersVisibleUnits(int keep, int expected)
    {
        var first = new BusCandidate<string>("offer", 1, "ore", new ItemKey("ore"), 1, null, 10);
        var second = new BusCandidate<string>("other", 2, "ore", new ItemKey("ore"), 1, null, 10);

        var plan = ImportBusTransferPlanner.PlanQuantities(new[] { first, second }, All, keep, Eligible);

        Assert.That(plan.Candidates.Sum(candidate => candidate.Units), Is.EqualTo(expected));
        Assert.That(plan.Candidates.Select(candidate => candidate.Item), Does.Not.Contain("other"));
    }

    [Test]
    public void ItemsWithoutIdentityOrFilteredOut_AreSkippedAndDoNotCountTowardKeep()
    {
        var applesOnly = new BusFilter(IOBusKind.Import, BusSlotConfig.New(0).With(itemRules: new[] { PartitionRule.ForSample("r", 0, new ItemKey("apple")) }),
            CanonicalAttributeSource.Instance);

        var plan = ImportBusTransferPlanner.Plan(new[]
        {
            Root("x", "apple", 1, identity: false),
            Root("p", "pear", 1),
            Root("a1", "apple", 1),
            Root("a2", "apple", 1),
        }, applesOnly, 1, Eligible);

        Assert.That(plan.Candidates, Is.EqualTo(new[] { "a2" }));
    }

    [Test]
    public void Refusal_IsAskedOnlyAboutAdmittedItems()
    {
        var applesOnly = new BusFilter(IOBusKind.Import, BusSlotConfig.New(0).With(itemRules: new[] { PartitionRule.ForSample("r", 0, new ItemKey("apple")) }),
            CanonicalAttributeSource.Instance);
        var asked = new List<string>();

        ImportBusTransferPlanner.Plan(new[] { Root("x", "apple", 1, identity: false), Root("p", "pear", 1), Root("a", "apple", 1) }, applesOnly, 0,
            item => { asked.Add(item); return null; });

        Assert.That(asked, Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void RefusedItems_AreCountedButNeverPlanned()
    {
        var refusals = new Dictionary<string, string> { ["a"] = "refused_a", ["b"] = "refused_b" };
        var plan = ImportBusTransferPlanner.Plan(new[] { Root("a", "apple", 4), Root("b", "pear", 2), Root("c", "plum", 1) }, All, 0,
            item => refusals.TryGetValue(item, out var key) ? key : null);

        Assert.That(plan.Candidates, Is.EqualTo(new[] { "c" }));
        Assert.That((plan.RefusedUnits, plan.FirstRefusalKey), Is.EqualTo((6, "refused_a")));
    }

    [Test]
    public void DuplicateRoots_AreListedOnce()
    {
        Assert.That(Plan(0, Root("a", "apple", 1, uniqueId: 7), Root("b", "apple", 1, uniqueId: 7)), Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void LockedAndPinnedRoots_ReportStuckAndLeaveKeepQuotaForRemovableItems()
    {
        var refusals = new Dictionary<string, string>
        {
            ["pinned_apple"] = "bus_refuse_pinned",
            ["locked_seed"] = "bus_refuse_locked",
        };
        var plan = ImportBusTransferPlanner.Plan(new[]
        {
            Root("pinned_apple", "apple", 1, uniqueId: 1),
            Root("locked_seed", "seed", 2, uniqueId: 2),
            Root("kept_apple", "apple", 1, uniqueId: 3),
            Root("moved_apple", "apple", 1, uniqueId: 4),
        }, All, keep: 1, item => refusals.TryGetValue(item, out var key) ? key : null);

        Assert.That(plan.Candidates, Is.EqualTo(new[] { "moved_apple" }));
        Assert.That((plan.RefusedUnits, plan.FirstRefusalKey), Is.EqualTo((3, "bus_refuse_pinned")));
    }
}
