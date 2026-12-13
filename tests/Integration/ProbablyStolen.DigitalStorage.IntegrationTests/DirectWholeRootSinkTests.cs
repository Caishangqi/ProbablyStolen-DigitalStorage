using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class DirectWholeRootSinkTests
{
    [Test]
    public void ExtractWholeRoot_FacadeMovesOnceThroughCellPreflight()
    {
        using var fixture = new IoPortTransferFixture();
        var root = fixture.AddRoot(fixture.DriveCell!, 501);
        var page = root.parentInventory;
        var counter = new GameGridInventory { Visible = true };
        SlotMarker Slot() => new(counter, root, capacity: root.unitCount);
        counter.SlotSearch = _ => Slot();
        var accepts = 0;
        counter.AfterAccept = _ => accepts++;
        var api = Facade(fixture);
        var source = ActionSource.OfMod("test");
        var checks = new List<bool>();

        Assert.That(api.ExtractWholeRoot(root, root.unitCount, counter, Slot(), Actionable.Modulate, source,
            detached => { checks.Add(detached); return true; }, _ => true, _ => true, false, () => true, out _), Is.EqualTo(DirectRootOutcome.Moved));
        Assert.That(api.ExtractWholeRoot(root, root.unitCount, counter, Slot(), Actionable.Modulate, source,
            _ => true, _ => true, _ => true, false, () => true, out _), Is.EqualTo(DirectRootOutcome.Refused));
        Assert.That(checks, Is.EqualTo(new[] { false, true }));
        Assert.That(counter.childItems, Is.EqualTo(new[] { root }));
        Assert.That(page.childItems, Is.Empty);
        Assert.That(accepts, Is.EqualTo(1));
    }

    [Test]
    public void ExtractWholeRoot_FacadeKeepsRotatedFlippedShapeOnCounter()
    {
        using var fixture = new IoPortTransferFixture();
        var root = fixture.AddRoot(fixture.DriveCell!, 501, new GameItem("asymmetric"));
        root.modifiedShape = root.modifiedShape with { flipped = true, orientation = 1 };
        var original = root.modifiedShape;
        var counter = new GameGridInventory(4, 2) { Visible = true };
        counter.SlotSearch = item => new SlotMarker(counter, item, capacity: 1, shape: new GridShape(0, 0));
        counter.ShapedSlotSearch = (item, units, shape) => new SlotMarker(counter, item,
            capacity: shape.minX == 1 ? units : 0, shape: shape);
        var slot = DirectInventorySlot.Find(counter, root, root.unitCount);
        Assert.That(slot, Is.Not.Null);

        var outcome = Facade(fixture).ExtractWholeRoot(root, root.unitCount, counter, slot!, Actionable.Modulate,
            ActionSource.OfMod("test"), _ => true, _ => true, _ => true, false, () => true, out _);

        Assert.That(outcome, Is.EqualTo(DirectRootOutcome.Moved));
        Assert.That(counter.childItems, Is.EqualTo(new[] { root }));
        Assert.That(root.modifiedShape, Is.EqualTo(original with { minX = 1 }));
    }

    [Test]
    public void ExtractWholeRoot_RelocationOnSourcePageInvalidatesViewAndRequiresExactRecovery()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 501);
        var page = (GameGridInventory)root.parentInventory!;
        var shape = root.modifiedShape;
        var movedShape = new GridShapeBuilder(shape).SetPosition(shape.minX + shape.width, shape.minY).shape;
        var counter = new GameGridInventory { Visible = true };
        var slot = new SlotMarker(counter, root, capacity: root.unitCount);
        page.AfterExpel = item => { item.modifiedShape = movedShape; page.Place(item); };
        var api = Facade(fixture);

        var outcome = api.ExtractWholeRoot(root, root.unitCount, counter, slot, Actionable.Modulate, ActionSource.OfMod("test"),
            _ => true, _ => true, _ => true, false, () => true, out var restored);

        Assert.That(outcome, Is.EqualTo(DirectRootOutcome.Uncertain));
        Assert.That(BasicCellHandler.Instance.IsLoaded(cell), Is.False);
        Assert.That(restored!(), Is.False);
        Assert.That(counter.childItems, Is.Empty);
        root.modifiedShape = shape;
        var key = StorageService.Identify(root);
        root.CanonicalIdentity = ItemKey.Of(root.identifier, "test", "changed");
        Assert.That(restored!(), Is.False);
        root.CanonicalIdentity = key;
        Assert.That(restored!(), Is.True);
    }

    [Test]
    public void Accept_SimulationDoesNotConsumeOrQueryNativeCallbacks()
    {
        var move = new Move();
        var authorized = 0;
        move.Counter.SlotSearch = _ => throw new InvalidOperationException("unexpected slot search");
        var sink = new DirectWholeRootSink(move.Root, 3, move.Counter, move.Slot(), _ => { authorized++; return true; },
            _ => true, _ => true, false, () => true);

        Assert.That(sink.Accept(move.Snapshot, Actionable.Simulate, ActionSource.OfMod("test")).IsMoved, Is.True);
        Assert.That(sink.Accept(move.Snapshot, Actionable.Simulate, ActionSource.OfMod("test")).IsMoved, Is.True);
        Assert.That(authorized, Is.Zero);
        Assert.That(move.Source.childItems, Is.EqualTo(new[] { move.Root }));
        move.Counter.SlotSearch = _ => move.Slot();
        Assert.That(move.Accept(sink), Is.EqualTo(DirectRootOutcome.Moved));
        Assert.That(authorized, Is.EqualTo(2));
    }

    private static IDirectWholeRootExtraction Facade(IoPortTransferFixture fixture)
    {
        var terminal = fixture.AddTerminal();
        var access = new ExternalAccessScope(item => CellPages.CellOfStored(item, out _), _ => true,
            fixture.Storage.Compact, () => 0, () => true, _ => { });
        return new NetworkStorageFacade(fixture.Storage, terminal, access, new ApiThread(), _ => { }, () => { }, () => true);
    }

    [Test]
    public void Accept_DirectPlacement_ConfirmsTheSameRootAndCount()
    {
        var move = new Move();
        move.Root.Children.Add(new GameItem("inside"));
        var sink = move.Sink(move.Slot());

        Assert.That(move.Accept(sink), Is.EqualTo(DirectRootOutcome.Moved));
        Assert.That(move.Counter.childItems, Is.EqualTo(new[] { move.Root }));
        Assert.That(move.Root.Children[0].identifier, Is.EqualTo("inside"));
        Assert.That(move.Root.unitCount, Is.EqualTo(3));
        Assert.That(move.Accept(sink), Is.EqualTo(DirectRootOutcome.Refused));
    }

    [TestCase("no_room")]
    [TestCase("partial")]
    [TestCase("nested")]
    [TestCase("different_cell")]
    public void Accept_SlotChangesAfterDetach_RestoresTheWholeRoot(string change)
    {
        var move = new Move();
        move.Counter.SlotSearch = _ => change switch
        {
            "no_room" => null,
            "partial" => move.Slot(capacity: 2),
            "nested" => new SlotMarker(new GameGridInventory(), move.Root, capacity: 3),
            _ => move.Slot(shape: new GridShape(1, 0))
        };

        Assert.That(move.Accept(move.Sink(move.Slot())), Is.EqualTo(DirectRootOutcome.Refused));
        Assert.That(move.Source.childItems, Is.EqualTo(new[] { move.Root }));
        Assert.That(move.Counter.childItems, Is.Empty);
        Assert.That(move.Root.unitCount, Is.EqualTo(3));
    }

    [TestCase(true, false, DirectRootOutcome.Moved)]
    [TestCase(false, false, DirectRootOutcome.Refused)]
    [TestCase(true, true, DirectRootOutcome.Refused)]
    public void Accept_MergeRequiresProtectionAndCanonicalIdentity(bool allowed, bool mismatch, DirectRootOutcome expected)
    {
        var move = new Move();
        var stack = new GameItem("root") { unitCount = 4, mayStackItemFunc = (_, _) => true, maxSlotAmountItemFunc = (_, _, _) => 10 };
        move.Root.mayStackItemFunc = (_, _) => true;
        if (mismatch) stack.CanonicalIdentity = ItemKey.Of("root", "test", "different");
        move.Counter.Place(stack);
        move.Counter.SlotSearch = _ => move.Slot(stack);

        Assert.That(move.Accept(move.Sink(move.Slot(stack), _ => allowed)), Is.EqualTo(expected));
        Assert.That(stack.unitCount, Is.EqualTo(expected == DirectRootOutcome.Moved ? 7 : 4));
        Assert.That(move.Root.unitCount, Is.EqualTo(expected == DirectRootOutcome.Moved ? 0 : 3));
        Assert.That(move.Counter.childItems, Is.EqualTo(new[] { stack }));
    }

    [Test]
    public void Accept_NativeCallbackChangesConfirmedQuantity_ReportsUncertain()
    {
        var move = new Move();
        move.Counter.AfterAccept = item => item.unitCount--;

        Assert.That(move.Accept(move.Sink(move.Slot())), Is.EqualTo(DirectRootOutcome.Uncertain));
        Assert.That(move.Counter.childItems, Is.EqualTo(new[] { move.Root }));
        Assert.That(move.Root.unitCount, Is.EqualTo(2));
    }

    [Test]
    public void Accept_LegacyWholeRootSink_StillAcceptsItsOwnSlotSearch()
    {
        var move = new Move();
        move.Counter.SlotSearch = _ => move.Slot(shape: new GridShape(1, 0));
        var legacy = new InventoryRootSink(move.Counter, wholeRootOnly: true);

        Assert.That(legacy.Accept(move.Snapshot, Actionable.Modulate, ActionSource.OfMod("test")).IsMoved, Is.True);
        Assert.That(legacy.MovedUnits, Is.EqualTo(3));
        Assert.That(move.Root.modifiedShape.minX, Is.EqualTo(1));
    }

    private sealed class Move : INativeRootSource
    {
        internal readonly GameItem Root = new("root") { unitCount = 3 };
        internal readonly GameGridInventory Source = new() { Visible = true };
        internal readonly GameGridInventory Counter = new() { Visible = true };

        internal Move()
        {
            Source.Place(Root);
            Counter.SlotSearch = _ => Slot();
        }

        internal RootSnapshot Snapshot => new(0, 0, 0, new BoundingSize(1, 2), new ItemKey("root"), 3, this);

        internal SlotMarker Slot(GameItem? stack = null, int capacity = 3, GridShape? shape = null) =>
            new(Counter, Root, stack, capacity, shape);

        internal DirectWholeRootSink Sink(SlotMarker slot, Func<GameItem, bool>? canMerge = null) =>
            new(Root, 3, Counter, slot, _ => true, canMerge ?? (_ => true), _ => true, false, () => true);

        internal DirectRootOutcome Accept(DirectWholeRootSink sink)
        {
            var result = sink.Accept(Snapshot, Actionable.Modulate, ActionSource.OfMod("test"));
            return result.IsMoved ? DirectRootOutcome.Moved : result.Outcome == TransferOutcome.Unowned
                ? DirectRootOutcome.Uncertain : DirectRootOutcome.Refused;
        }

        public GameItem Resolve(RootSnapshot root) => Root;

        public bool TryPeekFirst(out RootSnapshot root)
        {
            root = Snapshot;
            return true;
        }

        IEnumerable<RootSnapshot> IRootSource.Snapshot() => new[] { Snapshot };
    }
}
