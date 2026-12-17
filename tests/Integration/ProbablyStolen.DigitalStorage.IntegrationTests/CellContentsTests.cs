using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class CellContentsTests
{
    private GameItem _cell = null!;
    private GameGridInventory _page = null!;

    [SetUp]
    public void SetUp()
    {
        StoredRootKeys.Clear();
        _cell = CellInventoryFixture.Create();
        Assert.That(CellPages.TryAppendStripPage(_cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        _page = CellPages.Pages(_cell)[1];
    }

    [TearDown]
    public void TearDown()
    {
        BasicCellHandler.Instance.Invalidate(_cell);
        StoredRootKeys.Clear();
    }

    [Test]
    public void LoadView_LoadedCell_ReusesTheContentsWithoutReadingRoots()
    {
        Root("bread", 0);
        var first = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        var reads = _page.childItems.SnapshotReads;

        var second = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        Assert.That(second.Usage, Is.SameAs(first.Usage));
        Assert.That(_page.childItems.SnapshotReads, Is.EqualTo(reads));
    }

    [Test]
    public void PageCallbacks_DuringOwnMoveKeepTheContents_OutsideDropThem()
    {
        var root = Root("bread", 0);
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        var version = BasicCellHandler.Instance.Version(_cell);

        NativeItemMove.Mutate(_page, root, () => _page.Expel(root));
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.True);
        Assert.That(BasicCellHandler.Instance.Version(_cell), Is.Not.EqualTo(version), "Own moves still report a change.");

        _page.UncheckedAccept(root);
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.False);
    }

    [Test]
    public void PageCallbacks_OfAnotherCellDuringAnOwnMove_DropThatCellsContents()
    {
        var root = Root("bread", 0);
        var other = CellInventoryFixture.Create();
        Assert.That(CellPages.TryAppendStripPage(other, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var otherPage = CellPages.Pages(other)[1];
        var otherRoot = new GameItem("cheese") { modifiedShape = new GridShape(0, 0) };
        otherPage.Place(otherRoot);
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        BasicCellHandler.Instance.LoadView(other, CellWriteState.Writable);

        NativeItemMove.Mutate(_page, root, () => _page.Expel(root) && otherPage.Expel(otherRoot));

        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.True);
        Assert.That(BasicCellHandler.Instance.IsLoaded(other), Is.False);
        BasicCellHandler.Instance.Invalidate(other);
    }

    [Test]
    public void IsCurrent_ViewOfADroppedCell_IsStale()
    {
        Root("bread", 0);
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        Assert.That(BasicCellHandler.Instance.IsCurrent(_cell, view), Is.True);

        BasicCellHandler.Instance.Invalidate(_cell);
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        Assert.That(BasicCellHandler.Instance.IsCurrent(_cell, view), Is.False);
    }

    [Test]
    public void IsLoaded_ContentsMissedAnAppendedPage_DropsThem()
    {
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        Assert.That(CellPages.TryAppendStripPage(_cell, PageGeometry.Strip(new BoundingSize(2, 2), 16)), Is.True);

        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.False);
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        Assert.That(view.Pages.Count, Is.EqualTo(CellPages.Pages(_cell).Count));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void StoredRootChange_MovesTheVersionAndKeepsContentsWhoseTypeHeld(bool loaded)
    {
        var root = Root("bread", 0);
        var scheduled = new Queue<Action>();
        using var watch = Watch(scheduled.Enqueue);
        if (loaded) BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        var version = BasicCellHandler.Instance.Version(_cell);

        StoredItemReadScope.Changing(root);
        root.shortDescription = "touched";
        StoredItemChangePipeline.Report(root, restorable: true);

        Assert.That(BasicCellHandler.Instance.Version(_cell), Is.Not.EqualTo(version));
        Assert.That(scheduled, Has.Count.EqualTo(1));
        scheduled.Dequeue()();
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.EqualTo(loaded), "The type did not change.");
    }

    [Test]
    public void StoredRootTypeChange_UpdatesOnlyItsSlot()
    {
        var root = Root("bread", 0);
        var other = Root("cheese", 1);
        using var watch = Watch(_ => { });
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;
        var reads = _page.childItems.SnapshotReads;

        root.identifier = "toast";
        StoredItemChangePipeline.Report(root, restorable: false);
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        Assert.That(view.Usage, Is.SameAs(usage), "The contents were kept.");
        Assert.That(_page.childItems.SnapshotReads, Is.EqualTo(reads), "The page was not read again.");
        Assert.That(view.Usage.Contains(new ItemKey("bread")), Is.False);
        Assert.That(view.Usage.Get(new ItemKey("toast")).Pieces, Is.EqualTo(1));
        Assert.That(view.Usage.Get(new ItemKey("cheese")).Pieces, Is.EqualTo(1));
        Assert.That(view.Pages[1].KeyAt(0), Is.EqualTo(new ItemKey("toast")));
        Assert.That(StoredRootKeys.TryGetKept(other, out _), Is.True);
    }

    [Test]
    public void StoredRootAmountChange_MovesTheCountInPlace()
    {
        var root = Root("bread", 0);
        using var watch = Watch(_ => { });
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;
        var before = usage.Get(new ItemKey("bread"));

        root.unitCount = before.Units == 1 ? 3 : (int)before.Units + 2;
        StoredItemChangePipeline.ReportUnitCount(root);
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        Assert.That(view.Usage, Is.SameAs(usage));
        var after = view.Usage.Get(new ItemKey("bread"));
        Assert.That(after.Units, Is.EqualTo(root.unitCount));
        Assert.That(after.AreaUnits, Is.EqualTo(before.AreaUnits / before.Units * root.unitCount));
        Assert.That(after.Pieces, Is.EqualTo(1));
    }

    [Test]
    public void StoredRootAmountAndTypeChange_InOneBatch_MovesTheRecordedCount()
    {
        var root = Root("bread", 0);
        using var watch = Watch(_ => { });
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;
        var units = (int)usage.Get(new ItemKey("bread")).Units;

        root.unitCount = units + 1;
        StoredItemChangePipeline.ReportUnitCount(root);
        root.identifier = "toast";
        StoredItemChangePipeline.Report(root, restorable: false);
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        Assert.That(view.Usage, Is.SameAs(usage));
        Assert.That(view.Usage.Contains(new ItemKey("bread")), Is.False);
        Assert.That(view.Usage.Get(new ItemKey("toast")).Units, Is.EqualTo(units + 1));
    }

    [Test]
    public void StoredRootTypeChange_OfOneOfSeveralRoots_KeepsThePieceCounts()
    {
        var first = Root("bread", 0);
        Root("bread", 1);
        using var watch = Watch(_ => { });
        var before = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage.Get(new ItemKey("bread"));

        first.identifier = "toast";
        StoredItemChangePipeline.Report(first, restorable: false);
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;

        Assert.That(usage.Get(new ItemKey("bread")).Pieces, Is.EqualTo(1));
        Assert.That(usage.Get(new ItemKey("bread")).Units, Is.EqualTo(before.Units - first.unitCount));
        Assert.That(usage.Get(new ItemKey("toast")).Pieces, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StoredRootCountPending_WhenThisModMovesTheRoot_KeepsTheContentsAndTheTotals(bool partly)
    {
        var root = Root("bread", 0);
        root.unitCount = 5;
        var other = Root("bread", 1);
        using var watch = Watch(_ => { });
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        var size = new BoundingSize(1, 2);

        root.unitCount = 3;
        StoredItemChangePipeline.ReportUnitCount(root);
        // The move knows the root's live units, not the ones the contents still count.
        if (partly)
        {
            using (StoredItemChangePipeline.Silence()) root.unitCount = 2;
            view.RecordUnitsRemoved(1, 0, new ItemKey("bread"), 1, 2, size);
        }
        else
        {
            NativeItemMove.Mutate(_page, root, () => _page.Expel(root));
            view.RecordRemoved(1, 0, new ItemKey("bread"), 3, size);
        }

        AssertKeptAndMatchesAFullRead(view.Usage);
        Assert.That(view.Usage.Get(new ItemKey("bread")).Units, Is.EqualTo((partly ? 2 : 0) + other.unitCount));
    }

    [Test]
    public void StoredRootCountChangedByARead_AfterTheReadUpdatedTheCell_IsCountedOnce()
    {
        var root = Root("bread", 0);
        Root("bread", 1);
        root.unitCount = 5;
        using var watch = Watch(_ => { });
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;

        root.unitCount = 4;
        StoredItemChangePipeline.ReportUnitCount(root);
        using (StoredItemReadScope.Read(root))
        {
            root.unitCount = 3;
            StoredItemChangePipeline.ReportUnitCount(root);
            // A read of the same cell inside the read already moves the count to 3.
            BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        }

        AssertKeptAndMatchesAFullRead(usage);
    }

    [TestCase("footprint")]
    [TestCase("emptied")]
    [TestCase("unreadable")]
    public void StoredRootThatCanNoLongerBeCounted_IsSetAsideAlone(string change)
    {
        var root = Root("bread", 0);
        root.unitCount = 2;
        var other = Root("cheese", 1);
        using var watch = Watch(_ => { });
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        switch (change)
        {
            case "footprint":
                root.modifiedShape = root.modifiedShape with { globalWidth = 2 };
                break;
            case "emptied":
                root.unitCount = 0;
                break;
            default:
                root.ReadIdentityComponent = () => throw new InvalidOperationException("unreadable");
                break;
        }
        StoredItemChangePipeline.Report(root, restorable: false);

        AssertKeptAndMatchesAFullRead(view.Usage);
        Assert.That(view.Usage.Types.Keys, Is.EqualTo(new[] { new ItemKey("cheese") }));
        Assert.That(view.Pages[1].IsOccupied(0), Is.True, "The root still takes its slot.");
        Assert.That(CellPages.IsExcludedRoot(_cell, root), Is.True);
        Assert.That(CellPages.IsExcludedRoot(_cell, other), Is.False);
    }

    [Test]
    public void StoredRootSetAside_ChangingAgain_KeepsTheContents()
    {
        var root = Root("bread", 0);
        Root("cheese", 1);
        using var watch = Watch(_ => { });
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;
        root.unitCount = 0;
        StoredItemChangePipeline.ReportUnitCount(root);
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        root.shortDescription = "touched";
        StoredItemChangePipeline.Report(root, restorable: false);

        AssertKeptAndMatchesAFullRead(usage);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AmountCallback_OutsideAnOwnMove_RecountsOnlyThatSlotWhileChangesAreWatched(bool watched)
    {
        var root = Root("bread", 0);
        root.unitCount = 5;
        Root("cheese", 1);
        using var watch = watched ? Watch(_ => { }) : null;
        var usage = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable).Usage;

        root.unitCount = 3;
        _page.onSlotChangeAmountItemFunc!(root, _page, null);

        if (watched) AssertKeptAndMatchesAFullRead(usage);
        else Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.False, "Nothing would check the root later.");
    }

    [Test]
    public void Resolve_RootChangedWithoutAReport_CorrectsItsTypeAndKeepsTheContents()
    {
        var first = Root("bread", 0);
        var second = Root("bread", 1);
        var cheese = Root("cheese", 2);
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        var source = new CellRootSource(_cell, StorageService.Identify, new ItemKey("bread"), view);
        Assert.That(source.TryPeekFirst(out var offered), Is.True);
        first.identifier = second.identifier = "toast";

        var error = Assert.Throws<StoredRootIdentityMismatch>(new Action(() => source.Resolve(offered)));

        Assert.That(error!.IsStoredRootChange, Is.True);
        Assert.That(_page.childItems, Does.Contain(first), "Nothing moved.");
        Assert.That(view.Usage.Get(new ItemKey("toast")).Pieces, Is.EqualTo(2), "Other roots of the type are read again too.");
        Assert.That(source.TryPeekFirst(out _), Is.False);
        Assert.That(StoredRootKeys.TryGetKept(cheese, out _), Is.True, "Roots of other types keep theirs.");
        AssertKeptAndMatchesAFullRead(view.Usage);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MoveInto_ItemChangesOnEntry_RecordsWhatItBecameAndKeepsTheContents(bool readable)
    {
        Root("cheese", 1);
        using var watch = Watch(_ => { });
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        var item = new GameItem("bread");
        new GameGridInventory().Place(item);
        _page.onSlotAddItemEndFunc += (added, _, _) =>
        {
            if (!ReferenceEquals(added, item)) return;
            if (readable) item.identifier = "toast";
            else item.ReadIdentityComponent = () => throw new InvalidOperationException("unreadable");
        };
        var port = new CellRootPort(_cell, root => readable ? StorageService.Identify(root) : null, view);
        var offered = new ItemListSource(new[] { item }, new[] { new ItemKey("bread") }).Snapshot().Single();

        var step = port.MoveInto(offered, 1, 0, out var stored);
        Assert.That(step.IsMoved, Is.True);
        view.RecordStored(1, 0, stored, offered.Units, offered.Size);

        AssertKeptAndMatchesAFullRead(view.Usage);
        Assert.That(view.Usage.Types.Keys, Is.EquivalentTo(readable
            ? new[] { new ItemKey("cheese"), new ItemKey("toast") }
            : new[] { new ItemKey("cheese") }));
    }

    // The contents were updated in place, and they count what reading every root again counts.
    private void AssertKeptAndMatchesAFullRead(CellUsage usage)
    {
        var kept = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        Assert.That(kept.Usage, Is.SameAs(usage), "The contents were kept.");
        var slots = Enumerable.Range(0, 16).Select(slot => (kept.Pages[1].IsOccupied(slot), kept.KeyAt(1, slot), kept.Pages[1].UnitsAt(slot))).ToArray();
        StoredRootKeys.Clear();
        var read = CellPages.Read(_cell, StoredRootKeys.Identify, CellWriteState.Writable);
        Assert.That(usage.Types, Is.EquivalentTo(read.Usage.Types));
        Assert.That(usage.AreaUnits, Is.EqualTo(read.Usage.AreaUnits));
        Assert.That(slots, Is.EqualTo(Enumerable.Range(0, 16).Select(slot =>
            (read.Pages[1].IsOccupied(slot), read.KeyAt(1, slot), read.Pages[1].UnitsAt(slot)))));
    }

    private static IDisposable Watch(Action<Action> schedule)
    {
        var pipeline = new StoredItemChangePipeline(StoredItemLocator.Locate, () => false, schedule,
            StoredRootReconciler.ForCells(), CellPages.NotifyContentsChanged, () => { });
        StoredItemChangePipeline.Activate(pipeline);
        return new Closing(pipeline);
    }

    private sealed class Closing : IDisposable
    {
        private readonly StoredItemChangePipeline _pipeline;

        internal Closing(StoredItemChangePipeline pipeline) => _pipeline = pipeline;

        public void Dispose() => _pipeline.Close();
    }

    [Test]
    public void LayoutWrite_DropsTheContentsUnlessTheCallerFollowsIt()
    {
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        Assert.That(CellTags.TryReadLayout(_cell, out var layout), Is.True);

        CellTags.WriteLayout(_cell, layout!, contentsFollow: true);
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.True);

        CellTags.WriteLayout(_cell, layout!);
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.False);
    }

    [Test]
    public void Keep_CellDroppedDuringTheOperation_StaysDropped()
    {
        Root("bread", 0);
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        BasicCellHandler.Instance.Invalidate(_cell);

        BasicCellHandler.Instance.Keep(_cell, view);

        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.False);
    }

    [Test]
    public void Keep_AppendedPage_BecomesPartOfTheContents()
    {
        var view = BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        var pages = view.Pages.Count;
        view.AppendPage(PageGeometry.Strip(new BoundingSize(2, 2), 16));

        BasicCellHandler.Instance.Keep(_cell, view);

        Assert.That(BasicCellHandler.Instance.TryGetContents(_cell, out var kept, out _), Is.True);
        Assert.That(kept.Count, Is.EqualTo(pages + 1));
    }

    [Test]
    public void LoadSteps_CellChangesWhileLoading_DoesNotKeepTheResult()
    {
        Root("bread", 0);
        Root("cheese", 1);
        using var steps = BasicCellHandler.Instance.LoadSteps(_cell).GetEnumerator();
        Assert.That(steps.MoveNext(), Is.True);

        CellPages.QueueInventoryChange(_cell);
        while (steps.MoveNext()) { }

        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.False);
        foreach (var _ in BasicCellHandler.Instance.LoadSteps(_cell)) { }
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.True);
    }

    [Test]
    public void FindSample_UsesTheSlotTypesAndFollowsAChangedCell()
    {
        var bread = Root("bread", 0);
        var cheese = Root("cheese", 1);
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);

        Assert.That(BasicCellHandler.Instance.FindSample(_cell, new ItemKey("cheese")), Is.SameAs(cheese));
        Assert.That(BasicCellHandler.Instance.FindSample(_cell, new ItemKey("bread")), Is.SameAs(bread));
        Assert.That(BasicCellHandler.Instance.FindSample(_cell, new ItemKey("apple")), Is.Null);

        Assert.That(_page.Expel(bread), Is.True);
        Assert.That(BasicCellHandler.Instance.FindSample(_cell, new ItemKey("bread")), Is.Null, "A dropped cell has no samples.");
        BasicCellHandler.Instance.LoadView(_cell, CellWriteState.Writable);
        Assert.That(BasicCellHandler.Instance.FindSample(_cell, new ItemKey("bread")), Is.Null);
        Assert.That(BasicCellHandler.Instance.FindSample(_cell, new ItemKey("cheese")), Is.SameAs(cheese));
    }

    private GameItem Root(string id, int slot)
    {
        var root = new GameItem(id) { modifiedShape = new GridShape(slot, 0) };
        _page.Place(root);
        return root;
    }
}
