using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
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
        BasicCellHandler.Invalidate(_cell);
        StoredRootKeys.Clear();
    }

    [Test]
    public void LoadView_LoadedCell_ReusesTheContentsWithoutReadingRoots()
    {
        Root("bread", 0);
        var first = BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        var reads = _page.childItems.SnapshotReads;

        var second = BasicCellHandler.LoadView(_cell, CellWriteState.Writable);

        Assert.That(second.Usage, Is.SameAs(first.Usage));
        Assert.That(_page.childItems.SnapshotReads, Is.EqualTo(reads));
    }

    [Test]
    public void PageCallbacks_DuringOwnMoveKeepTheContents_OutsideDropThem()
    {
        var root = Root("bread", 0);
        BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        var version = BasicCellHandler.Version(_cell);

        NativeItemMove.Mutate(_page, () => _page.Expel(root));
        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.True);
        Assert.That(BasicCellHandler.Version(_cell), Is.Not.EqualTo(version), "Own moves still report a change.");

        _page.UncheckedAccept(root);
        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.False);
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
        BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        BasicCellHandler.LoadView(other, CellWriteState.Writable);

        NativeItemMove.Mutate(_page, () => _page.Expel(root) && otherPage.Expel(otherRoot));

        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.True);
        Assert.That(BasicCellHandler.IsLoaded(other), Is.False);
        BasicCellHandler.Invalidate(other);
    }

    [Test]
    public void IsCurrent_ViewOfADroppedCell_IsStale()
    {
        Root("bread", 0);
        var view = BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        Assert.That(BasicCellHandler.IsCurrent(_cell, view), Is.True);

        BasicCellHandler.Invalidate(_cell);
        BasicCellHandler.LoadView(_cell, CellWriteState.Writable);

        Assert.That(BasicCellHandler.IsCurrent(_cell, view), Is.False);
    }

    [Test]
    public void IsLoaded_ContentsMissedAnAppendedPage_DropsThem()
    {
        BasicCellHandler.LoadView(_cell, CellWriteState.Writable);

        Assert.That(CellPages.TryAppendStripPage(_cell, PageGeometry.Strip(new BoundingSize(2, 2), 16)), Is.True);

        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.False);
        var view = BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        Assert.That(view.Pages.Count, Is.EqualTo(CellPages.Pages(_cell).Count));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void StoredRootChange_LoadedCellWaitsForTheCheck_UnloadedCellStartsItsLoadOver(bool loaded)
    {
        var root = Root("bread", 0);
        var scheduled = new Queue<Action>();
        var checks = new StoredRootChecks<GameItem, GameItem>(scheduled.Enqueue, StoredItemChanges.StillMatches,
            BasicCellHandler.InvalidateWithRoots, () => { });
        StoredItemChanges.Activate(new StoredItemChanges(StoredItemChanges.Locate, () => false, checks));
        try
        {
            if (loaded) BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
            var version = BasicCellHandler.Version(_cell);

            StoredItemChanges.Changing(root);
            root.shortDescription = "touched";
            StoredItemChanges.Changed(root, restorable: true);

            Assert.That(BasicCellHandler.Version(_cell) == version, Is.EqualTo(loaded));
            Assert.That(scheduled, Has.Count.EqualTo(1));
            scheduled.Dequeue()();
            Assert.That(BasicCellHandler.IsLoaded(_cell), Is.EqualTo(loaded), "The type did not change.");
        }
        finally
        {
            StoredItemChanges.Activate(null);
            checks.Close();
        }
    }

    [Test]
    public void LayoutWrite_DropsTheContentsUnlessTheCallerFollowsIt()
    {
        BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        Assert.That(CellTags.TryReadLayout(_cell, out var layout), Is.True);

        CellTags.WriteLayout(_cell, layout!, contentsFollow: true);
        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.True);

        CellTags.WriteLayout(_cell, layout!);
        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.False);
    }

    [Test]
    public void Keep_CellDroppedDuringTheOperation_StaysDropped()
    {
        Root("bread", 0);
        var view = BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        BasicCellHandler.Invalidate(_cell);

        BasicCellHandler.Keep(_cell, view);

        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.False);
    }

    [Test]
    public void Keep_AppendedPage_BecomesPartOfTheContents()
    {
        var view = BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        var pages = view.Pages.Count;
        view.AppendPage(PageGeometry.Strip(new BoundingSize(2, 2), 16));

        BasicCellHandler.Keep(_cell, view);

        Assert.That(BasicCellHandler.TryGetContents(_cell, out var kept, out _), Is.True);
        Assert.That(kept.Count, Is.EqualTo(pages + 1));
    }

    [Test]
    public void LoadSteps_CellChangesWhileLoading_DoesNotKeepTheResult()
    {
        Root("bread", 0);
        Root("cheese", 1);
        using var steps = BasicCellHandler.LoadSteps(_cell).GetEnumerator();
        Assert.That(steps.MoveNext(), Is.True);

        CellPages.QueueInventoryChange(_cell);
        while (steps.MoveNext()) { }

        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.False);
        foreach (var _ in BasicCellHandler.LoadSteps(_cell)) { }
        Assert.That(BasicCellHandler.IsLoaded(_cell), Is.True);
    }

    [Test]
    public void FindSample_UsesTheSlotTypesAndFollowsAChangedCell()
    {
        var bread = Root("bread", 0);
        var cheese = Root("cheese", 1);
        BasicCellHandler.LoadView(_cell, CellWriteState.Writable);

        Assert.That(BasicCellHandler.FindSample(_cell, new ItemKey("cheese")), Is.SameAs(cheese));
        Assert.That(BasicCellHandler.FindSample(_cell, new ItemKey("bread")), Is.SameAs(bread));
        Assert.That(BasicCellHandler.FindSample(_cell, new ItemKey("apple")), Is.Null);

        Assert.That(_page.Expel(bread), Is.True);
        Assert.That(BasicCellHandler.FindSample(_cell, new ItemKey("bread")), Is.Null, "A dropped cell has no samples.");
        BasicCellHandler.LoadView(_cell, CellWriteState.Writable);
        Assert.That(BasicCellHandler.FindSample(_cell, new ItemKey("bread")), Is.Null);
        Assert.That(BasicCellHandler.FindSample(_cell, new ItemKey("cheese")), Is.SameAs(cheese));
    }

    private GameItem Root(string id, int slot)
    {
        var root = new GameItem(id) { modifiedShape = new GridShape(slot, 0) };
        _page.Place(root);
        return root;
    }
}
