using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class ExportBusWorkTests
{
    private static readonly ItemKey Apple = new("apple");
    private static readonly ItemKey Pear = new("pear");
    private static readonly ItemKey Plum = new("plum");
    private static readonly ItemKey RedApple = ItemKey.Of("apple", "color", "red");

    /// <summary>A network of whole roots and targets with room for a number of roots.</summary>
    private sealed class World
    {
        internal readonly Dictionary<ItemKey, Queue<long>> Roots = new();
        internal readonly Dictionary<int, int> Room = new();
        internal int? SharedRoom { get; set; }
        internal readonly List<(int Slot, ItemKey Key, long Units)> Moves = new();
        internal readonly HashSet<int> Failing = new();
        internal readonly Dictionary<(int Slot, string ItemId), long> Held = new();
        internal readonly HashSet<int> Unreadable = new();
        internal bool Offline;

        internal long? TargetUnits(int slot, string itemId)
        {
            if (Unreadable.Contains(slot)) return null;
            Held.TryGetValue((slot, itemId), out var held);
            return held + Moves.Where(move => move.Slot == slot && move.Key.Identifier == itemId).Sum(move => move.Units);
        }

        internal World With(ItemKey key, int roots, long unitsEach = 1)
        {
            if (!Roots.TryGetValue(key, out var queue)) Roots[key] = queue = new Queue<long>();
            for (var i = 0; i < roots; i++) queue.Enqueue(unitsEach);
            return this;
        }

        internal ExportStock Stock()
        {
            var counter = new KeyCounter();
            foreach (var (key, roots) in Roots) counter.Add(key, roots.Sum());
            return new ExportStock(counter);
        }

        internal ExportStep Transfer(int slot, ItemKey key, int maxPieces, long maxUnits)
        {
            if (Offline) return new ExportStep(0, 0, ExportStop.Offline);
            if (Failing.Contains(slot)) return new ExportStep(0, 0, ExportStop.Failed);
            var roots = Roots.TryGetValue(key, out var queue) ? queue : new Queue<long>();
            int pieces = 0;
            long units = 0;
            while (pieces < maxPieces)
            {
                if (roots.Count == 0) return new ExportStep(pieces, units, ExportStop.SourceEmpty);
                if (units + roots.Peek() > maxUnits) return new ExportStep(pieces, units, ExportStop.LimitReached);
                if (SharedRoom is <= 0 || Room.TryGetValue(slot, out var room) && room <= 0)
                    return new ExportStep(pieces, units, ExportStop.Room);
                if (SharedRoom is { } shared) SharedRoom = shared - 1;
                if (Room.ContainsKey(slot)) Room[slot]--;
                var root = roots.Dequeue();
                Moves.Add((slot, key, root));
                pieces++;
                units += root;
            }

            return new ExportStep(pieces, units, ExportStop.None);
        }
    }

    private static PartitionRule ItemRule(int position, ItemKey sample) => PartitionRule.ForSample("i" + position, position, sample);

    private static PartitionRule GlobalRule(int position, string identifier) =>
        new("g" + position, position, null, null,
            new[] { new PartitionCondition(PartitionFieldRegistry.Item, PartitionOperator.Is, PartitionValue.Of(identifier)) });

    private static ExportSlotInput Slot(int ordinal, PartitionRule[] items, PartitionRule[]? globals = null,
        IBusQuantityPolicySource? limits = null) =>
        new(ordinal, new BusFilter(IOBusKind.Export, BusSlotConfig.New(ordinal).With(itemRules: items, globalRules: globals ?? Array.Empty<PartitionRule>()),
            CanonicalAttributeSource.Instance), CanonicalAttributeSource.Instance, limits ?? BusQuantityPolicySource.Unlimited);

    private static IBusQuantityPolicySource Limits(params AdvancedLogisticsNode[] nodes) =>
        BusQuantityPolicySource.Of(AdvancedLogisticsConfig.Of(nodes));

    private static IBusQuantityPolicySource Floor(int units, params string[] rules) =>
        Limits(rules.Select(rule => new AdvancedLogisticsNode(rule, sourceFloor: QuantityLimit.Of(units))).ToArray());

    private static ExportBusRun Run(World world, IReadOnlyList<ExportSlotInput> slots, BusSchedulingMode mode = BusSchedulingMode.Default,
        BusScheduleCursor? cursor = null, int budget = 64, ExportStock? stock = null, RestockLatch? latch = null) =>
        ExportBusWork.Run(slots, mode, cursor ?? new BusScheduleCursor(), new Random(7), new BusTransferContext(budget),
            stock ?? world.Stock(), latch ?? new RestockLatch(), world.TargetUnits, world.Transfer);

    [Test]
    public void Default_SendsTheFirstEntryUntilTheNetworkRunsOutThenTheNext()
    {
        var world = new World().With(Apple, 3).With(Pear, 3);

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }) }, budget: 4);

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Apple, Apple, Apple, Pear }));
    }

    [Test]
    public void Budget_StopsTheRunAndReportsMayHaveMore()
    {
        var world = new World().With(Apple, 10);

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }) }, budget: 4);

        Assert.That(world.Moves, Has.Count.EqualTo(4));
        Assert.That((run.DidWork, run.HasMore), Is.EqualTo((true, true)));
        Assert.That(run.Results[0].MovedUnits, Is.EqualTo(4));
        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.None));
    }

    [Test]
    public void RoundRobin_RotatesBetweenSlotsAndStaysWhenNothingMoved()
    {
        var world = new World().With(Apple, 10).With(Pear, 10);
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple) }), Slot(1, new[] { ItemRule(0, Pear) }) };
        var cursor = new BusScheduleCursor();

        Run(world, slots, BusSchedulingMode.RoundRobin, cursor, budget: 1);
        Run(world, slots, BusSchedulingMode.RoundRobin, cursor, budget: 1);
        Run(world, slots, BusSchedulingMode.RoundRobin, cursor, budget: 1);
        Assert.That(world.Moves.Select(move => move.Slot), Is.EqualTo(new[] { 0, 1, 0 }));

        var empty = new World();
        var stuck = new BusScheduleCursor { Slot = 1 };
        Run(empty, slots, BusSchedulingMode.RoundRobin, stuck, budget: 1);
        Assert.That(stuck.Slot, Is.EqualTo(1), "A run that moved nothing does not move the cursor.");
    }

    [Test]
    public void Default_DoesNotRewriteRoundRobinCursors()
    {
        var world = new World().With(Apple, 1).With(Pear, 1);
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }), Slot(1, new[] { ItemRule(0, Apple) }) };
        var cursor = new BusScheduleCursor { Slot = 0 };
        cursor.SetEntry(0, 0);

        Run(world, slots, BusSchedulingMode.Default, cursor);

        Assert.That((cursor.Slot, cursor.EntryOf(0)), Is.EqualTo((0, 0)));
    }

    [Test]
    public void Chunk_RetryMovesCursorPastTheLastRetriedEntry()
    {
        var world = new World().With(Apple, 2).With(Pear, 1);
        var limits = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(1)));
        var cursor = new BusScheduleCursor();

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }, limits: limits) },
            BusSchedulingMode.RoundRobin, cursor, budget: 3);

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Apple, Pear, Apple }));
        Assert.That(cursor.EntryOf(0), Is.EqualTo(1));
    }

    [Test]
    public void RoundRobin_UsesTheLastWorkedEntryWhenSharedTargetHasOneSpace()
    {
        var world = new World().With(Apple, 10).With(Pear, 10);
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }) };
        var cursor = new BusScheduleCursor();

        for (var i = 0; i < 3; i++)
        {
            world.SharedRoom = 1;
            Run(world, slots, BusSchedulingMode.RoundRobin, cursor);
        }

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Apple, Pear, Apple }));
    }

    [Test]
    public void RoundRobin_UsesTheLastWorkedSlotWhenSharedTargetHasOneSpace()
    {
        var world = new World().With(Apple, 10).With(Pear, 10);
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple) }), Slot(1, new[] { ItemRule(0, Pear) }) };
        var cursor = new BusScheduleCursor();

        for (var i = 0; i < 3; i++)
        {
            world.SharedRoom = 1;
            Run(world, slots, BusSchedulingMode.RoundRobin, cursor);
        }

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Apple, Pear, Apple }));
    }

    [Test]
    public void RoundRobin_RotatesBetweenEntriesOfASlot()
    {
        var world = new World().With(Apple, 10).With(Pear, 10);
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }) };
        var cursor = new BusScheduleCursor();

        for (var i = 0; i < 3; i++) Run(world, slots, BusSchedulingMode.RoundRobin, cursor, budget: 1);

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Apple, Pear, Apple }));
    }

    [Test]
    public void SourceFloor_CountsEveryKeyOfTheItemId()
    {
        var world = new World().With(Apple, 3).With(RedApple, 3);

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: Floor(4, "i0")) });

        Assert.That(world.Moves.Sum(move => move.Units), Is.EqualTo(2), "Six apples of any kind minus four kept.");
    }

    [Test]
    public void SourceFloor_AfterPartialMerge_UsesLiveUnitsForTheNextKey()
    {
        var pages = new MemoryCellPages();
        var cell = new BasicCellInventory(MemoryCellPages.EmptyView(StorageCellTier.All[0]), pages);
        var size = new BoundingSize(1, 1);
        var player = new PlayerSource("tester");
        cell.Insert(new MemoryInventory().With(size, Apple, 5).With(size, RedApple, 5), Actionable.Modulate, player);
        var initial = new KeyCounter();
        cell.GetAvailableStacks(initial);
        var stock = new ExportStock(initial);
        var first = new StackMergeSink(pages, 2);
        var second = new StackMergeSink(pages, 5);
        var allowances = new List<long>();
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: Floor(5, "i0")) };

        var run = ExportBusWork.Run(slots, BusSchedulingMode.Default, new BusScheduleCursor(), new Random(7),
            new BusTransferContext(64), stock, new RestockLatch(), (_, _) => 0, (_, key, _, allowance) =>
            {
                var sink = allowances.Count == 0 ? first : second;
                allowances.Add(allowance);
                sink.Allowance = allowance;
                var result = cell.ExtractFirstRoot(key, sink, player);
                return new ExportStep(result.ExtractedUnits > 0 ? 1 : 0, result.ExtractedUnits, ExportStop.None);
            });

        Assert.That(allowances, Is.EqualTo(new long[] { 5, 3 }));
        Assert.That((first.Received, second.Received), Is.EqualTo((2, 3)));
        Assert.That(run.Results[0].MovedUnits, Is.EqualTo(5));
        Assert.That(stock.UnitsOfId(Apple.Identifier), Is.EqualTo(5));
        Assert.That(pages.Roots.Sum(root => root.Units), Is.EqualTo(5));
        Assert.That(cell.GetStoredItemCount(), Is.EqualTo(5));
    }

    [TestCase(10, 6, true, 6)]
    [TestCase(10, 6, false, 0)]
    [TestCase(10, 10, false, 10)]
    [TestCase(10, 12, true, 10)]
    public void ExportRequest_CapsOnlyExistingStackMerges(int rootUnits, long allowance, bool hasStack, int expected) =>
        Assert.That(ExportStackLimit.Request(rootUnits, allowance, hasStack), Is.EqualTo(expected));

    private sealed class StackMergeSink : IRootSink
    {
        private readonly MemoryCellPages _pages;
        private readonly int _room;

        internal StackMergeSink(MemoryCellPages pages, int room) => (_pages, _room) = (pages, room);

        internal long Allowance { get; set; }
        internal int Received { get; private set; }

        public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source)
        {
            if (mode == Actionable.Simulate) return TransferStep.Moved;
            Received = Math.Min(_room, ExportStackLimit.Request((int)root.Units, Allowance, existingStack: true));
            _pages.KeepUnits(root, root.Units - Received);
            return TransferStep.Returned;
        }
    }

    [Test]
    public void SourceFloor_WithWholeRoots_CanKeepMore()
    {
        var world = new World().With(Apple, 2, unitsEach: 5);

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: Floor(3, "i0")) });

        Assert.That(world.Moves.Sum(move => move.Units), Is.EqualTo(5), "The second root would leave fewer than three.");
    }

    [Test]
    public void Room_StopsTheKeyButNotTheSlot()
    {
        var world = new World().With(Apple, 3).With(Pear, 3);
        world.Room[0] = 2;

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }) });

        Assert.That(world.Moves, Has.Count.EqualTo(2));
        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.Room));
        Assert.That(run.Results[0].ReasonKey, Is.EqualTo(ExportBusWork.RoomReason));
    }

    [Test]
    public void LastDaytimeExport_WaitsForItemsAndCanRefillAfterRestock()
    {
        var world = new World().With(Apple, 1);
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple) }) };

        var run = Run(world, slots);

        Assert.That(run.Results[0].MovedUnits, Is.EqualTo(1));
        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.Items));
        Assert.That(run.HasMore, Is.False);
        Assert.That(Run(world.With(Apple, 1), slots).Results[0].MovedUnits, Is.EqualTo(1));
    }

    [Test]
    public void PartialDaytimeRun_ThatReachesTheSourceFloorWaitsForItems()
    {
        var world = new World().With(Apple, 3, unitsEach: 2);

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: Floor(3, "i0")) });

        Assert.That(run.Results[0].MovedUnits, Is.EqualTo(2));
        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.Items));
    }

    [Test]
    public void FullTarget_WaitsForRoom()
    {
        var world = new World().With(Apple, 3);
        world.Room[0] = 0;

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }) });

        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.Room));
        Assert.That(run.Results[0].ReasonKey, Is.EqualTo(ExportBusWork.RoomReason));
    }

    [Test]
    public void MissingItems_WaitForTheNetwork()
    {
        var run = Run(new World().With(Pear, 1), new[] { Slot(0, new[] { ItemRule(0, Apple) }) });

        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.Items));
        Assert.That(run.DidWork, Is.False);
    }

    [Test]
    public void Failure_StopsTheSlotButNotTheOthers()
    {
        var world = new World().With(Apple, 3);
        world.Failing.Add(0);

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }), Slot(1, new[] { ItemRule(0, Apple) }) });

        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.Fault));
        Assert.That(run.Results[0].ReasonKey, Is.EqualTo(ExportBusWork.FailedReason));
        Assert.That(world.Moves.All(move => move.Slot == 1) && world.Moves.Count == 3, Is.True);
    }

    [Test]
    public void Offline_StopsTheWholeRun()
    {
        var world = new World().With(Apple, 3);
        world.Offline = true;

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }), Slot(1, new[] { ItemRule(0, Apple) }) });

        Assert.That(run.Results.Keys, Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public void TwoSlots_DoNotClaimTheSameUnits()
    {
        var world = new World().With(Apple, 3);
        var asked = new List<long>();
        var stock = world.Stock();

        ExportBusWork.Run(new[] { Slot(0, new[] { ItemRule(0, Apple) }), Slot(1, new[] { ItemRule(0, Apple) }) },
            BusSchedulingMode.Default, new BusScheduleCursor(), new Random(1), new BusTransferContext(64), stock,
            new RestockLatch(), (_, _) => 0, (slot, key, pieces, units) => { asked.Add(units); return world.Transfer(slot, key, pieces, units); });

        Assert.That(asked, Is.EqualTo(new[] { 3L }), "The second slot sees nothing left.");
    }

    [Test]
    public void OneKey_IsHandledOncePerSlotEvenWhenTwoEntriesMatchIt()
    {
        var world = new World().With(Apple, 5);
        world.Room[0] = 2;
        var calls = 0;

        ExportBusWork.Run(new[] { Slot(0, new[] { ItemRule(0, Apple) }, new[] { GlobalRule(0, "apple") }) },
            BusSchedulingMode.Default, new BusScheduleCursor(), new Random(1), new BusTransferContext(64), world.Stock(),
            new RestockLatch(), (_, _) => 0, (slot, key, pieces, units) => { calls++; return world.Transfer(slot, key, pieces, units); });

        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void GlobalRules_MatchAnyKeyAndStillPassTheWholeFilter()
    {
        var world = new World().With(Apple, 1).With(Pear, 1).With(Plum, 1);

        Run(world, new[] { Slot(0, Array.Empty<PartitionRule>(), new[] { GlobalRule(0, "pear"), GlobalRule(1, "plum") }) });

        Assert.That(world.Moves.Select(move => move.Key), Is.EquivalentTo(new[] { Pear, Plum }));
    }

    [TestCase(PartitionOperator.Is, "pear", "pear")]
    [TestCase(PartitionOperator.IsNot, "apple", "pear,plum")]
    [TestCase(PartitionOperator.IsNot, "plum", "apple,pear")]
    public void EditedItemRule_MatchesConditionsIndependentlyOfSample(PartitionOperator op, string operand, string expected)
    {
        var world = new World().With(Apple, 1).With(Pear, 1).With(Plum, 1);
        var rule = ItemRule(0, Apple).With(conditions: new[]
        {
            new PartitionCondition(PartitionFieldRegistry.Item, op, PartitionValue.Of(operand))
        });

        Run(world, new[] { Slot(0, new[] { rule }) });

        Assert.That(world.Moves.Select(move => move.Key.Identifier), Is.EqualTo(expected.Split(',')));
    }

    [Test]
    public void BookedUnits_EqualWhatTheTransfersReported()
    {
        var world = new World().With(Apple, 4, unitsEach: 3).With(Pear, 2, unitsEach: 2);
        var stock = world.Stock();

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }, limits: Floor(1, "i0", "i1")) }, stock: stock);

        var moved = world.Moves.Sum(move => move.Units);
        Assert.That(stock.UnitsOfId("apple") + stock.UnitsOfId("pear"), Is.EqualTo(12 + 4 - moved));
    }

    [Test]
    public void SameInputs_GiveTheSameMoves()
    {
        IEnumerable<(int, ItemKey, long)> Once()
        {
            var world = new World().With(Apple, 5).With(Pear, 5);
            Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }), Slot(1, new[] { ItemRule(0, Pear) }) },
                BusSchedulingMode.Random, budget: 6);
            return world.Moves;
        }

        Assert.That(Once(), Is.EqualTo(Once()));
    }

    [Test]
    public void ChunkOfOne_DrainsEverythingInOneRun()
    {
        var world = new World().With(Apple, 5);
        var chunk = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(1)));

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: chunk) });

        Assert.That(world.Moves, Has.Count.EqualTo(5));
        Assert.That((run.Results[0].Wait, run.HasMore), Is.EqualTo((BusWait.Items, false)));
    }

    [Test]
    public void Chunk_InterleavesTheSlotsOfOneRun()
    {
        var world = new World().With(Apple, 2).With(Pear, 2);
        var chunk = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(1)));

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: chunk), Slot(1, new[] { ItemRule(0, Pear) }, limits: chunk) });

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Apple, Pear, Apple, Pear }));
    }

    [Test]
    public void Chunk_OfOneRuleSharesAllowanceAcrossItemVariants()
    {
        var world = new World().With(Apple, 1, unitsEach: 2).With(RedApple, 4).With(Pear, 1);
        var chunk = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(3)));

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: chunk), Slot(1, new[] { ItemRule(0, Pear) }) });

        Assert.That(world.Moves.Select(move => (move.Slot, move.Units)),
            Is.EqualTo(new[] { (0, 2L), (0, 1L), (1, 1L), (0, 1L), (0, 1L), (0, 1L) }));
    }

    [Test]
    public void Chunk_UnderfilledVisitRetriesTheNextWholeRootAfterYielding()
    {
        var world = new World().With(Apple, 2, unitsEach: 3).With(Pear, 1);
        var chunk = Limits(new AdvancedLogisticsNode("i0", targetCeiling: QuantityLimit.Of(6), transferChunk: QuantityLimit.Of(5)));

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: chunk), Slot(1, new[] { ItemRule(0, Pear) }) });

        Assert.That(world.Moves.Select(move => (move.Key, move.Units)), Is.EqualTo(new[] { (Apple, 3L), (Pear, 1L), (Apple, 3L) }));
    }

    [Test]
    public void Chunk_SmallerThanEveryRoot_StillMovesOneWholeRootPerVisit()
    {
        var world = new World().With(Apple, 2, unitsEach: 5);
        var chunk = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(2)));

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: chunk) });

        Assert.That(world.Moves.Select(move => move.Units), Is.EqualTo(new[] { 5L, 5L }));
    }

    [Test]
    public void Chunk_FallbackNeverPassesTheCeiling()
    {
        var world = new World().With(Apple, 2, unitsEach: 5);
        var limits = Limits(new AdvancedLogisticsNode("i0", targetCeiling: QuantityLimit.Of(4), transferChunk: QuantityLimit.Of(2)));

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: limits) });

        Assert.That(world.Moves, Is.Empty);
        Assert.That((run.Results[0].Wait, run.Results[0].ReasonKey), Is.EqualTo((BusWait.Items, QuantityPlanner.TargetLevelReason)));
    }

    [Test]
    public void Ceiling_CountsWhatTheTargetAlreadyHolds()
    {
        var world = new World().With(Apple, 10);
        world.Held[(0, "apple")] = 2;
        var limits = Limits(new AdvancedLogisticsNode("i0", targetCeiling: QuantityLimit.Of(5)));

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: limits) });

        Assert.That(world.Moves, Has.Count.EqualTo(3));
        Assert.That((run.Results[0].Wait, run.Results[0].ReasonKey), Is.EqualTo((BusWait.Items, QuantityPlanner.TargetLevelReason)));
    }

    [Test]
    public void TargetLevel_OfOneKey_StillWaitsForTheNetworkItemsOfTheOthers()
    {
        var world = new World().With(Apple, 10);
        world.Held[(0, "apple")] = 10;
        var limits = Limits(new AdvancedLogisticsNode("i0", targetCeiling: QuantityLimit.Of(10)));

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }, limits: limits) });

        Assert.That(world.Moves, Is.Empty);
        Assert.That((run.Results[0].Wait, run.Results[0].ReasonKey), Is.EqualTo((BusWait.Items, QuantityPlanner.TargetLevelReason)));
    }

    [Test]
    public void SourceFloor_WithAChunk_WaitsForItemsWithoutBlamingTheTarget()
    {
        var world = new World().With(Apple, 10);
        var limits = Limits(new AdvancedLogisticsNode("i0", sourceFloor: QuantityLimit.Of(10), transferChunk: QuantityLimit.Of(5)));

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: limits) });

        Assert.That(world.Moves, Is.Empty);
        Assert.That((run.Results[0].Wait, run.Results[0].ReasonKey), Is.EqualTo((BusWait.Items, (string?)null)));
    }

    [Test]
    public void Restock_StartsBelowTheThresholdAndFillsToTheCeiling()
    {
        var world = new World().With(Apple, 20);
        var latch = new RestockLatch();
        var slots = new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: Limits(new AdvancedLogisticsNode("i0",
            targetCeiling: QuantityLimit.Of(6), restockThreshold: QuantityLimit.Of(3)))) };
        world.Held[(0, "apple")] = 4;

        Run(world, slots, latch: latch);
        Assert.That(world.Moves, Is.Empty, "Between the threshold and the ceiling a target that was not refilling waits.");

        world.Held[(0, "apple")] = 2;
        Run(world, slots, latch: latch);
        Assert.That(world.Moves, Has.Count.EqualTo(4));

        world.Held[(0, "apple")] = 1;
        Run(world, slots, latch: latch);
        Assert.That(world.Moves, Has.Count.EqualTo(4), "Once full, a drop above the threshold does not restart it.");
    }

    [Test]
    public void PendingLimit_BlocksItsRuleOnly()
    {
        var world = new World().With(Apple, 2).With(Pear, 2);
        var limits = Limits(new AdvancedLogisticsNode("i0", sourceFloor: QuantityLimit.Pending));

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }, limits: limits) });

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Pear, Pear }));
        Assert.That(run.Results[0].ReasonKey, Is.EqualTo(QuantityPlanner.BlockedReason));
    }

    [Test]
    public void UnreadableLimits_BlockEveryItemRuleButNotGlobalOnlyItems()
    {
        var world = new World().With(Apple, 2).With(Pear, 2);

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, new[] { GlobalRule(0, "pear") },
            BusQuantityPolicySource.Unreadable) });

        Assert.That(world.Moves.Select(move => move.Key), Is.EqualTo(new[] { Pear, Pear }));
        Assert.That(run.Results[0].ReasonKey, Is.EqualTo(QuantityPlanner.BlockedReason));
    }

    [Test]
    public void UnreadableTarget_FaultsTheSlot()
    {
        var world = new World().With(Apple, 2);
        world.Unreadable.Add(0);
        var limits = Limits(new AdvancedLogisticsNode("i0", targetCeiling: QuantityLimit.Of(5)));

        var run = Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: limits) });

        Assert.That(world.Moves, Is.Empty);
        Assert.That(run.Results[0].Wait, Is.EqualTo(BusWait.Fault));
    }

    [Test]
    public void ChunkOfZero_MovesOneWholeRootPerVisit()
    {
        var world = new World().With(Apple, 3);
        var chunk = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(0)));

        Run(world, new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: chunk) });

        Assert.That(world.Moves, Has.Count.EqualTo(3));
    }

    [Test]
    public void LaterRounds_RevisitOnlyChunkedKeys()
    {
        var world = new World().With(Apple, 3).With(Pear, 5);
        var stock = world.Stock();
        var pearCalls = 0;
        var limits = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(1)));

        var run = ExportBusWork.Run(new[] { Slot(0, new[] { ItemRule(0, Apple), ItemRule(1, Pear) }, limits: limits) },
            BusSchedulingMode.Default, new BusScheduleCursor(), new Random(1), new BusTransferContext(64), stock,
            new RestockLatch(), world.TargetUnits, (slot, key, pieces, units) =>
            {
                if (key != Pear) return world.Transfer(slot, key, pieces, units);
                pearCalls++;
                return new ExportStep(0, 0, ExportStop.Room, stuckUnits: 5);
            });

        Assert.That(world.Moves, Has.Count.EqualTo(3));
        Assert.That((pearCalls, run.Results[0].StuckUnits), Is.EqualTo((1, 5)));
    }

    [Test]
    public void WholeRootRetry_KeepsWhatTheFirstTryReported()
    {
        var world = new World().With(Apple, 1, unitsEach: 5);
        var calls = 0;
        var limits = Limits(new AdvancedLogisticsNode("i0", transferChunk: QuantityLimit.Of(2)));

        var run = ExportBusWork.Run(new[] { Slot(0, new[] { ItemRule(0, Apple) }, limits: limits) },
            BusSchedulingMode.Default, new BusScheduleCursor(), new Random(1), new BusTransferContext(64), world.Stock(),
            new RestockLatch(), world.TargetUnits, (slot, key, pieces, units) => ++calls == 1
                ? new ExportStep(0, 0, ExportStop.LimitReached, stuckUnits: 3)
                : world.Transfer(slot, key, pieces, units));

        Assert.That((run.Results[0].MovedUnits, run.Results[0].StuckUnits), Is.EqualTo((5, 3)));
    }
}
