using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class NetworkStorageFacadeTests
{
    private static readonly IActionSource Caller = ActionSource.OfMod("test");

    private IoPortTransferFixture _fixture = null!;
    private NetworkStorageFacade _api = null!;
    private GameItem _cell = null!;

    [SetUp]
    public void SetUp()
    {
        _fixture = new IoPortTransferFixture();
        _cell = _fixture.DriveCell!;
        var access = new ExternalAccessScope(item => CellPages.CellOfStored(item, out _), _ => true,
            _fixture.Storage.QueuePageCleanup, () => 0, () => true, _ => { });
        _api = new NetworkStorageFacade(_fixture.Storage, _fixture.AddTerminal(), access, new ApiThread(), _ => { }, () => true);
    }

    [TearDown]
    public void TearDown() => _fixture.Dispose();

    [TestCase(Route.Type)]
    [TestCase(Route.Root)]
    [TestCase(Route.Slot)]
    public void Extraction_KeepsTheContentsOfTheOtherRoots(Route route)
    {
        var root = _fixture.AddRoot(_cell, 501, new GameItem("bread") { unitCount = 3 });
        var other = _fixture.AddRoot(_cell, 502, new GameItem("cheese") { unitCount = 2 });
        var usage = Load();
        var extracted = 0;
        _fixture.Storage.Extracted += () => extracted++;
        var counter = Counter();

        Assert.That(Take(route, root, counter), Is.True);

        Assert.That(counter.childItems, Is.EqualTo(new[] { root }));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(extracted, Is.EqualTo(1));
        Assert.That(_fixture.Roots(_cell), Is.EqualTo(new[] { other }));
        AssertKeptAndMatchesAFullRead(usage);
    }

    [TestCase(Route.Type)]
    [TestCase(Route.Root)]
    [TestCase(Route.Slot)]
    public void Extraction_WhenACallbackTakesAnotherRoot_ReadsTheCellAgain(Route route)
    {
        var root = _fixture.AddRoot(_cell, 501, new GameItem("bread") { unitCount = 3 });
        var other = _fixture.AddRoot(_cell, 502, new GameItem("cheese") { unitCount = 2 });
        // The page stays in use, so compaction has no reason to drop the contents.
        _fixture.AddRoot(_cell, 503, new GameItem("onion") { unitCount = 4 });
        var page = (GameGridInventory)root.parentInventory!;
        Load();
        page.AfterExpel = item =>
        {
            if (!ReferenceEquals(item, root)) return;
            page.Expel(other);
            new GameGridInventory().Place(other);
        };

        Assert.That(Take(route, root, Counter()), Is.True);

        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.False);
        var read = _fixture.Storage.ReadCell(_cell)!.View.Usage;
        Assert.That(read.Types.Select(entry => (entry.Key.Identifier, entry.Value.Units)), Is.EqualTo(new[] { ("onion", 4L) }));
    }

    [TestCase(Route.Type)]
    [TestCase(Route.Root)]
    [TestCase(Route.Slot)]
    public void Extraction_IntoAFreePlaceForPartOfTheRoot_LeavesItWholeInStorage(Route route)
    {
        var root = _fixture.AddRoot(_cell, 501, new GameItem("bread") { unitCount = 3 });
        var usage = Load();
        var counter = Counter(room: 2);

        Assert.That(Take(route, root, counter), Is.False);

        Assert.That(counter.childItems, Is.Empty);
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(_fixture.Roots(_cell), Is.EqualTo(new[] { root }));
        AssertKeptAndMatchesAFullRead(usage);
    }

    [TestCase(Route.Type, false)]
    [TestCase(Route.Type, true)]
    [TestCase(Route.Root, false)]
    [TestCase(Route.Root, true)]
    public void Extraction_OntoAStackWithRoomForPart_TopsItUpAndKeepsTheRestWhole(Route route, bool freePlace)
    {
        var root = _fixture.AddRoot(_cell, 501, new GameItem("bread") { unitCount = 10 });
        _fixture.AddRoot(_cell, 502, new GameItem("cheese") { unitCount = 2 });
        var usage = Load();
        var stack = new GameItem("bread") { unitCount = 15 };
        var counter = new GameGridInventory { Visible = true };
        counter.Place(stack);
        counter.SlotSearch = item => stack.unitCount < 20 ? new SlotMarker(counter, item, stack, 20 - stack.unitCount)
            : freePlace ? new SlotMarker(counter, item, capacity: item.unitCount) : null;

        var result = route == Route.Type ? _api.Extract(new ItemKey("bread"), 10, counter, Actionable.Modulate, Caller)
            : _api.ExtractRoot(root, 10, counter, Actionable.Modulate, Caller);

        Assert.That(result, Is.EqualTo(freePlace ? new StorageResult(10, StorageStatus.Done) : new StorageResult(5, StorageStatus.Partial)));
        Assert.That((stack.unitCount, root.unitCount), Is.EqualTo((20, 5)));
        Assert.That(counter.childItems, Is.EqualTo(freePlace ? new[] { stack, root } : new[] { stack }));
        Assert.That(_fixture.Roots(_cell).Contains(root), Is.EqualTo(!freePlace));
        AssertKeptAndMatchesAFullRead(usage);
    }

    [Test]
    public void ExtractWholeRoot_OntoAStackWithRoomForPart_MovesNothing()
    {
        var root = _fixture.AddRoot(_cell, 501, new GameItem("bread") { unitCount = 10 });
        var stack = new GameItem("bread") { unitCount = 15 };
        var counter = new GameGridInventory { Visible = true };
        counter.Place(stack);
        counter.SlotSearch = item => new SlotMarker(counter, item, stack, 5);

        var result = ((IWholeRootExtraction)_api).ExtractWholeRoot(root, counter, Actionable.Modulate, Caller);

        Assert.That(result.Status, Is.EqualTo(StorageStatus.Rejected));
        Assert.That((stack.unitCount, root.unitCount), Is.EqualTo((15, 10)));
    }

    [TestCase(Route.Type)]
    [TestCase(Route.Root)]
    [TestCase(Route.Slot)]
    public void Extraction_OfARootThatChangedUnnoticed_CorrectsItsRecordAndMovesNothing(Route route)
    {
        var root = _fixture.AddRoot(_cell, 501, new GameItem("bread"));
        _fixture.AddRoot(_cell, 502, new GameItem("cheese"));
        var usage = Load();
        var changed = ItemKey.Of("bread", "test", "changed");
        root.CanonicalIdentity = changed;
        var counter = Counter();

        Assert.That(Take(route, root, counter), Is.False);

        Assert.That(counter.childItems, Is.Empty);
        Assert.That(usage.Contains(changed), Is.True);
        AssertKeptAndMatchesAFullRead(usage);
        if (route != Route.Type) Assert.That(Take(route, root, counter), Is.True, "The corrected record finds the root.");
    }

    [Test]
    public void Insert_FromAnInventoryTheTerminalMustNotUse_IsRejected()
    {
        var item = new GameItem("bread");
        var source = new GameGridInventory();
        source.Place(item);
        Assert.That(_api.Insert(item, 1, Actionable.Simulate, Caller).Status, Is.EqualTo(StorageStatus.Done));
        // A registered scope whose owner is not running yet is closed to every transfer.
        _fixture.Storage.InventoryPolicies.Freeze(new[]
        {
            KeyValuePair.Create(new Identifier("test", "machine"),
                new InventoryScope("test", inventoryTypeNames: new[] { typeof(GameGridInventory).FullName! }))
        });

        Assert.That(_api.Insert(item, 1, Actionable.Simulate, Caller).Status, Is.EqualTo(StorageStatus.Rejected));
        Assert.That(_api.Insert(item, 1, Actionable.Modulate, Caller).Status, Is.EqualTo(StorageStatus.Rejected));
        Assert.That(source.childItems, Is.EqualTo(new[] { item }));
    }

    [Test]
    public void Insert_WhenAListenerFails_StillReportsTheStoredRoot()
    {
        var item = new GameItem("bread") { unitCount = 4 };
        new GameGridInventory().Place(item);
        _fixture.Storage.Stored += (_, _) => throw new InvalidOperationException("Synthetic listener failure.");

        var result = _api.Insert(item, 4, Actionable.Modulate, Caller);

        Assert.That(result, Is.EqualTo(new StorageResult(4, StorageStatus.Done)));
        Assert.That(CellPages.CellOfStored(item, out _), Is.SameAs(_cell));
    }

    private bool Take(Route route, GameItem root, GameGridInventory counter) => route switch
    {
        Route.Type => _api.Extract(new ItemKey("bread"), 1, counter, Actionable.Modulate, Caller).Status == StorageStatus.Done,
        Route.Root => _api.ExtractRoot(root, root.unitCount, counter, Actionable.Modulate, Caller).Status == StorageStatus.Done,
        _ => ((IDirectWholeRootExtraction)_api).ExtractWholeRoot(root, root.unitCount, counter,
            new SlotMarker(counter, root, capacity: root.unitCount), Actionable.Modulate, Caller, _ => true, _ => true, _ => true,
            false, () => true, out _) == DirectRootOutcome.Moved
    };

    private static GameGridInventory Counter(int? room = null)
    {
        var counter = new GameGridInventory { Visible = true };
        counter.SlotSearch = item => new SlotMarker(counter, item, capacity: room ?? item.unitCount);
        return counter;
    }

    private CellUsage Load()
    {
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.True);
        return usage;
    }

    private void AssertKeptAndMatchesAFullRead(CellUsage usage)
    {
        var kept = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        Assert.That(kept.Usage, Is.SameAs(usage), "The contents were kept.");
        var read = _fixture.ReadCell(_cell);
        Assert.That(usage.Types, Is.EquivalentTo(read.Usage.Types));
        Assert.That(usage.AreaUnits, Is.EqualTo(read.Usage.AreaUnits));
        Assert.That(Enumerable.Range(0, 16).Select(slot => kept.KeyAt(1, slot)), Is.EqualTo(Enumerable.Range(0, 16).Select(slot => read.KeyAt(1, slot))));
    }

    public enum Route
    {
        Type,
        Root,
        Slot
    }
}
