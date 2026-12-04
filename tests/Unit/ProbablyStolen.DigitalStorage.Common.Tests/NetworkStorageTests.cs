using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class NetworkStorageTests
{
    private static readonly BoundingSize OneByOne = new(1, 1);
    private static readonly ItemKey Apple = new("item.apple");
    private static readonly ItemKey Pear = new("item.pear");
    private static readonly IActionSource Player = new PlayerSource("tester");

    private static InventoryHandler Cell(CellPartition partition, params ItemKey[] stored)
    {
        var inventory = new BasicCellInventory(
            MemoryCellPages.EmptyView(StorageCellTier.All[0], partition: partition), new MemoryCellPages());
        foreach (var key in stored)
            inventory.Insert(new MemoryInventory().With(OneByOne, key.Identifier, 1), Actionable.Modulate, Player);
        return new InventoryHandler(inventory, partition);
    }

    private static CellPartition Whitelist(params ItemKey[] keys) => Partitions.Whitelist(keys);

    private static int[] Order(NetworkStorage network, IRootStorage[] mounted, ItemKey key) =>
        network.InsertOrder(key, Player).Select(storage => Array.IndexOf(mounted, storage)).ToArray();

    private static (NetworkStorage Network, IRootStorage[] Cells) Mount(params (int Priority, IRootStorage Storage)[] cells)
    {
        var network = new NetworkStorage();
        foreach (var (priority, storage) in cells) network.Mount(priority, storage);
        return (network, cells.Select(cell => cell.Storage).ToArray());
    }

    [TestCase(false, 0, 10, 0, 0)]
    [TestCase(true, 0, 0, 0, 0)]
    [TestCase(true, 0, 2, 8, 0)]
    [TestCase(true, 0, 10, 8, 5)]
    [TestCase(true, 3, 10, 5, 2)]
    public void HopperActivationVisitsEveryMatchAcrossCells(bool enabled, int keep, int space, int apples, int pears)
    {
        var mounted = Enumerable.Range(0, 2).Select(_ => new MemoryCellPages())
            .Select(pages => (Cell: pages, Inventory: new BasicCellInventory(
                MemoryCellPages.EmptyView(StorageCellTier.All[0]), pages))).ToArray();
        var cells = mounted.Select(pair => pair.Inventory).ToArray();
        foreach (var cell in cells)
            cell.Insert(new MemoryInventory().With(OneByOne, Apple, 4), Actionable.Modulate, Player);
        cells[1].Insert(new MemoryInventory().With(OneByOne, Pear, 5).With(OneByOne, "other", 1), Actionable.Modulate, Player);
        var allowed = new System.Collections.Generic.HashSet<string>();
        if (enabled) allowed.UnionWith(new[] { Apple.Identifier, Pear.Identifier });
        var moved = new HopperExport().Move(mounted, (pages, _, page) => new MemoryCellPages.StoredSource(pages, null, page),
            allowed.Contains, keep, limit => new HopperTestSink(limit, () => space-- > 0), Player);
        Assert.That(moved, Is.EqualTo(apples + pears));
        Assert.That(cells.Sum(cell => Stacks(cell).Get(Apple)), Is.EqualTo(8 - apples));
        Assert.That(cells.Sum(cell => Stacks(cell).Get(Pear)), Is.EqualTo(5 - pears));
        Assert.That(Stacks(cells[1]).Get(new ItemKey("other")), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LargeHopperRunsResumePastEarlyPagesAndRefusedStacks(bool filterEarlyStacks)
    {
        var pages = new MemoryCellPages();
        var cell = new BasicCellInventory(MemoryCellPages.EmptyView(StorageCellTier.All[2]), pages);
        var stock = new MemoryInventory();
        const int earlyStacks = 1024;
        for (var i = 0; i < earlyStacks; i++) stock.With(OneByOne, Apple, 1);
        stock.With(OneByOne, Pear, 5);
        cell.Insert(stock, Actionable.Modulate, Player);
        Assert.That(pages.Roots.Count, Is.EqualTo(earlyStacks + 1));

        var cursor = new HopperExport();
        var calls = 0;
        long moved = 0;
        do
        {
            var reads = 0;
            var attempts = 0;
            moved += cursor.Move(new[] { (pages, cell) }, (memory, _, index) =>
            {
                reads++;
                return new MemoryCellPages.StoredSource(memory, null, index);
            }, id => !filterEarlyStacks || id == Pear.Identifier, 2, limit =>
            {
                attempts++;
                return new OnlyPearSink(limit);
            }, Player);
            Assert.That(reads, Is.LessThanOrEqualTo(HopperExport.MaxPages));
            Assert.That(attempts, Is.LessThanOrEqualTo(HopperExport.MaxAttempts));
            Assert.That(++calls, Is.LessThan(earlyStacks / HopperExport.MaxAttempts + 10));
        } while (cursor.HasMore);
        Assert.That(calls, Is.GreaterThan(1));
        Assert.That(moved, Is.EqualTo(3));
        Assert.That(Stacks(cell).Get(Apple), Is.EqualTo(earlyStacks));
        Assert.That(Stacks(cell).Get(Pear), Is.EqualTo(2));
    }

    private sealed class OnlyPearSink : IRootSink
    {
        private readonly HopperTestSink _accept;
        internal OnlyPearSink(long limit) => _accept = new HopperTestSink(limit, () => true);
        public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source) =>
            root.Key.Equals(Pear) ? _accept.Accept(root, mode, source) : TransferStep.Rejected(StoreRejection.PhysicalLimit);
    }

    private sealed class HopperTestSink : IRootSink
    {
        private readonly long _limit;
        private readonly Func<bool> _hasRoom;
        internal HopperTestSink(long limit, Func<bool> hasRoom) => (_limit, _hasRoom) = (limit, hasRoom);

        public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source)
        {
            if (mode == Actionable.Simulate) return TransferStep.Moved;
            if (!_hasRoom()) return TransferStep.Rejected(StoreRejection.PhysicalLimit);
            if (root.Units <= _limit)
            {
                MemoryInventory.Detach(root);
                return TransferStep.Moved;
            }
            ((MemoryCellPages.StoredSource)root.Origin!).Owner.KeepUnits(root, root.Units - _limit);
            return TransferStep.Returned;
        }
    }

    private static CellPartition HeatBelow(PartitionMode mode, int heat) => CellPartition.From(new PartitionConfig(mode, new[]
    {
        new PartitionRule("heat", 0, null, null, new[]
        {
            new PartitionCondition(PartitionFieldRegistry.Heat, PartitionOperator.Lt, PartitionValue.Of(heat))
        })
    }), CanonicalAttributeSource.Instance);

    [Test]
    public void UndecidableCell_IsSkippedAndTheNextCellStoresTheItem()
    {
        // A legacy identity records no heat, so the first cell cannot decide and the second takes the item.
        var undecided = Cell(HeatBelow(PartitionMode.Whitelist, 40));
        var open = Cell(CellPartition.Unfiltered);
        var (network, _) = Mount((5, undecided), (0, open));

        var result = network.Insert(new MemoryInventory().With(OneByOne, "item.apple", 1), Actionable.Modulate, Player);

        Assert.That(result.InsertedUnits, Is.EqualTo(1));
        Assert.That(Stacks(open).Get(Apple), Is.EqualTo(1));
        Assert.That(Stacks(undecided).Get(Apple), Is.Zero);
    }

    [Test]
    public void OnlyUndecidableCells_ReportTheUndecidableReason()
    {
        var (network, _) = Mount((0, Cell(HeatBelow(PartitionMode.Blacklist, 40))), (0, Cell(Whitelist(Pear))));

        var result = network.Insert(new MemoryInventory().With(OneByOne, "item.apple", 1), Actionable.Modulate, Player);

        Assert.That(result.InsertedUnits, Is.Zero);
        Assert.That(result.StoppedBy.Rejection, Is.EqualTo(StoreRejection.PartitionUnknown),
            "Undecidable outranks a plain exclusion, and a blacklist never admits what it cannot decide.");
    }

    [Test]
    public void InvalidPartition_ReportsItsReasonAndRefusesEverything()
    {
        var invalid = CellPartition.Invalid(PartitionMode.Whitelist, CellPartitionFailure.MalformedRule);
        var (network, _) = Mount((0, Cell(invalid)), (0, Cell(Whitelist(Pear))));

        var result = network.Insert(new MemoryInventory().With(OneByOne, "item.apple", 1), Actionable.Modulate, Player);

        Assert.That(result.StoppedBy.Rejection, Is.EqualTo(StoreRejection.PartitionInvalid));
    }

    [Test]
    public void PreferredCellsInMountOrderThenOthers()
    {
        // A whitelist listing the type and a cell already holding it are equally preferred; mount order decides.
        var (network, cells) = Mount((0, Cell(CellPartition.Unfiltered)), (0, Cell(CellPartition.Unfiltered, Apple)),
            (0, Cell(Whitelist(Apple))), (0, Cell(CellPartition.Unfiltered)));

        Assert.That(Order(network, cells, Apple), Is.EqualTo(new[] { 1, 2, 0, 3 }));
    }

    [Test]
    public void HigherPriorityGroupsComeFirst_EachWithTwoPasses()
    {
        // Priority groups high to low, the two passes run inside each group.
        var (network, cells) = Mount((0, Cell(CellPartition.Unfiltered)), (5, Cell(CellPartition.Unfiltered)),
            (0, Cell(CellPartition.Unfiltered, Apple)), (5, Cell(Whitelist(Apple))), (-3, Cell(CellPartition.Unfiltered, Apple)));

        Assert.That(Order(network, cells, Apple), Is.EqualTo(new[] { 3, 1, 2, 0, 4 }));
    }

    [Test]
    public void PartitionExcludesACellWhateverItsPriority()
    {
        var (network, cells) = Mount((999, Cell(Whitelist(Pear))), (-999, Cell(CellPartition.Unfiltered)));

        var result = network.Insert(new MemoryInventory().With(OneByOne, "item.apple", 1), Actionable.Modulate, Player);

        Assert.That(result.InsertedUnits, Is.EqualTo(1));
        Assert.That(Units(cells[0], Apple), Is.Zero);
        Assert.That(Units(cells[1], Apple), Is.EqualTo(1));
    }

    [Test]
    public void OnlyMismatchedPartitions_RejectWithPartitionRejected()
    {
        var (network, _) = Mount((0, Cell(Whitelist(Pear))));
        var items = new MemoryInventory().With(OneByOne, "item.apple", 1);

        var result = network.Insert(items, Actionable.Modulate, Player);

        Assert.That(result.StoppedBy.Rejection, Is.EqualTo(StoreRejection.PartitionRejected));
        Assert.That(items.Units("item.apple"), Is.EqualTo(1));
    }

    [Test]
    public void ClearedPartition_AcceptsEverything()
    {
        var (network, _) = Mount((0, Cell(Whitelist())));

        Assert.That(network.Insert(new MemoryInventory().With(OneByOne, "item.apple", 1), Actionable.Modulate, Player)
            .InsertedUnits, Is.EqualTo(1));
    }

    [Test]
    public void BlacklistedCell_IsPreferredOnlyWhenItAlreadyHoldsTheType()
    {
        var blacklist = Partitions.Blacklist(Pear);
        var empty = Cell(blacklist);
        var holding = Cell(blacklist, Apple);

        Assert.That(empty.IsPreferredStorageFor(Apple, Player), Is.False);
        Assert.That(holding.IsPreferredStorageFor(Apple, Player), Is.True);
        Assert.That(empty.IsPreferredStorageFor(Pear, Player), Is.False);
    }

    [Test]
    public void ReadOnlyHandler_RefusesInsertionButStillExtracts()
    {
        var inner = new BasicCellInventory(MemoryCellPages.EmptyView(StorageCellTier.All[0]), new MemoryCellPages());
        inner.Insert(new MemoryInventory().With(OneByOne, "item.apple", 2), Actionable.Modulate, Player);
        var (network, _) = Mount((0, new InventoryHandler(inner, CellPartition.Unfiltered, allowInsertion: false)));
        var bag = new MemoryInventory();

        var inserted = network.Insert(new MemoryInventory().With(OneByOne, "item.apple", 1), Actionable.Modulate, Player);
        var extracted = network.Extract(Apple, 1, bag, Actionable.Modulate, Player);

        Assert.That(inserted.StoppedBy.Rejection, Is.EqualTo(StoreRejection.ReadOnly));
        Assert.That(extracted.ExtractedUnits, Is.EqualTo(2));
        Assert.That(bag.Units("item.apple"), Is.EqualTo(2));
    }

    [Test]
    public void ExtractOrder_LowestPriorityFirst_MountOrderWithin()
    {
        var (network, cells) = Mount((5, Cell(CellPartition.Unfiltered)), (0, Cell(CellPartition.Unfiltered)),
            (-2, Cell(CellPartition.Unfiltered)), (0, Cell(CellPartition.Unfiltered)), (5, Cell(CellPartition.Unfiltered)));

        Assert.That(network.ExtractOrder().Select(storage => Array.IndexOf(cells, storage)), Is.EqualTo(new[] { 2, 1, 3, 0, 4 }));
        Assert.That(new NetworkStorage().ExtractOrder(), Is.Empty);
    }

    [Test]
    public void Extract_TakesFromLowPriorityFirstAndSpansCells()
    {
        var (network, cells) = Mount((5, Cell(CellPartition.Unfiltered, Apple)), (0, Cell(CellPartition.Unfiltered, Apple)));
        var bag = new MemoryInventory();

        var first = network.Extract(Apple, 1, bag, Actionable.Modulate, Player);
        Assert.That(first.ExtractedUnits, Is.EqualTo(1));
        Assert.That(Units(cells[1], Apple), Is.Zero, "The priority 0 cell gives first.");
        Assert.That(Units(cells[0], Apple), Is.EqualTo(1));

        var rest = network.Extract(Apple, 5, bag, Actionable.Modulate, Player);
        Assert.That(rest.ExtractedUnits, Is.EqualTo(1));
        Assert.That(rest.StoppedBy.Outcome, Is.EqualTo(TransferOutcome.SourceEmpty));
        Assert.That(bag.Units("item.apple"), Is.EqualTo(2));
    }

    [Test]
    public void Insert_MovesEveryRootAndMergesStacks()
    {
        var (network, _) = Mount((0, Cell(CellPartition.Unfiltered)), (0, Cell(CellPartition.Unfiltered)));
        var items = new MemoryInventory().With(OneByOne, "item.apple", 3).With(OneByOne, "item.pear", 2);

        var result = network.Insert(items, Actionable.Modulate, Player);
        var counter = new KeyCounter();
        network.GetAvailableStacks(counter);

        Assert.That(result.StoppedBy.Outcome, Is.EqualTo(TransferOutcome.SourceEmpty));
        Assert.That(result.InsertedUnits, Is.EqualTo(5));
        Assert.That(counter.Get(Apple) + counter.Get(Pear), Is.EqualTo(5));
        Assert.That(items.Roots, Is.Empty);
    }

    [Test]
    public void Insert_Enforces256TypeLimitAcrossLargeBatchAndRetainsRemainder()
    {
        var cell = new BasicCellInventory(
            MemoryCellPages.EmptyView(StorageCellTier.All[0]), new MemoryCellPages());
        var network = new NetworkStorage();
        network.Mount(0, new InventoryHandler(cell, CellPartition.Unfiltered));
        var items = new MemoryInventory();
        for (var index = 0; index < 307; index++)
            items.With(OneByOne, $"item.type_{index}", 1);

        var result = network.Insert(items, Actionable.Modulate, Player);

        Assert.That(result.InsertedUnits, Is.EqualTo(256));
        Assert.That(result.StoppedBy.Rejection, Is.EqualTo(StoreRejection.TypeLimit));
        Assert.That(cell.View.TypeCount, Is.EqualTo(256));
        Assert.That(items.Roots, Has.Count.EqualTo(51));
    }

    [Test]
    public void Simulate_ChangesNothing()
    {
        var (network, cells) = Mount((0, Cell(CellPartition.Unfiltered)));
        var items = new MemoryInventory().With(OneByOne, "item.apple", 3);

        var result = network.Insert(items, Actionable.Simulate, Player);

        Assert.That(result.InsertedUnits, Is.EqualTo(3));
        Assert.That(items.Units("item.apple"), Is.EqualTo(3));
        Assert.That(Units(cells[0], Apple), Is.Zero);
    }

    private static long Units(IRootStorage storage, ItemKey key)
    {
        var counter = new KeyCounter();
        storage.GetAvailableStacks(counter);
        return counter.Get(key);
    }

    private static KeyCounter Stacks(IRootStorage storage)
    {
        var counter = new KeyCounter();
        storage.GetAvailableStacks(counter);
        return counter;
    }
}
