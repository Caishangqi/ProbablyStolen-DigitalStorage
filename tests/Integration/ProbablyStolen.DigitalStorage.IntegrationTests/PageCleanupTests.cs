using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class PageCleanupTests
{
    private IoPortTransferFixture _fixture = null!;
    private GameItem _terminal = null!;
    private GameItem _cell = null!;

    [SetUp]
    public void SetUp()
    {
        _fixture = new IoPortTransferFixture();
        _terminal = _fixture.AddTerminal();
        _cell = _fixture.DriveCell!;
    }

    [TearDown]
    public void TearDown() => _fixture.Dispose();

    [TestCase(false)]
    [TestCase(true)]
    public void TakingTheLastItemOfAPageAndStoringItAgain_KeepsThePagesAndContents(bool export)
    {
        Fill("bread", 16);
        var last = Store("cheese");
        var tabs = CellInventoryFixture.Tabs(_cell);
        var page = last.parentInventory;
        var usage = _fixture.Storage.ReadCell(_cell)!.View.Usage;

        for (var round = 0; round < 3; round++)
        {
            if (export) Export(last);
            else Take(last);
            Assert.That(CellInventoryFixture.Tabs(_cell), Is.SameAs(tabs));
            Assert.That(_fixture.Pages(_cell), Has.Length.EqualTo(3));

            Assert.That(_fixture.Store(_terminal, last).Status, Is.EqualTo(TerminalInsertionStatus.Success));
            Assert.That(last.parentInventory, Is.SameAs(page), "The emptied page takes the item back.");
            Assert.That(_fixture.Storage.ReadCell(_cell)!.View.Usage, Is.SameAs(usage), "The cell was not read again.");
        }
    }

    [Test]
    public void RemoveEmptyPages_DropsAnEmptyMiddlePage_WithoutReadingTheCellAgain()
    {
        var first = Fill("bread", 16);
        var middle = Fill("cheese", 16);
        var tail = Store("onion");
        foreach (var item in middle) Take(item);
        var before = _fixture.Storage.ReadCell(_cell)!.View;
        var reads = _fixture.Pages(_cell)[1].childItems.SnapshotReads;

        _fixture.Storage.RemoveEmptyPages(_cell);

        Assert.That(_fixture.Pages(_cell), Has.Length.EqualTo(3));
        Assert.That(BasicCellHandler.Instance.IsLoaded(_cell), Is.True);
        Assert.That(BasicCellHandler.Instance.IsCurrent(_cell, before), Is.False, "Page indices of older views moved.");
        var kept = _fixture.Storage.ReadCell(_cell)!.View;
        Assert.That(_fixture.Pages(_cell)[1].childItems.SnapshotReads, Is.EqualTo(reads + 1),
            "Only the swap's own check of the kept roots reads the page.");
        var read = _fixture.ReadCell(_cell);
        Assert.That(kept.Usage.Types, Is.EquivalentTo(read.Usage.Types));
        Assert.That(kept.Usage.AreaUnits, Is.EqualTo(read.Usage.AreaUnits));
        for (var page = 1; page < read.Pages.Count; page++)
            Assert.That(Enumerable.Range(0, 16).Select(slot => kept.KeyAt(page, slot)),
                Is.EqualTo(Enumerable.Range(0, 16).Select(slot => read.KeyAt(page, slot))));

        // Moves after the cleanup find their roots at the new page indices.
        Take(tail);
        Take(first[0]);
        Assert.That(_fixture.Roots(_cell), Is.EquivalentTo(first.Skip(1)));
    }

    [TestCase(15, false)]
    [TestCase(16, true)]
    public void CleanUpPages_LeavesAFewEmptyPages(int empty, bool removed)
    {
        var item = Store("bread");
        AddEmptyPages(empty);
        _fixture.Storage.QueuePageCleanup(_cell);

        _fixture.Storage.CleanUpPages();

        Assert.That(_fixture.Pages(_cell), Has.Length.EqualTo(removed ? 2 : 2 + empty));
        Take(item);
    }

    [Test]
    public void CleanUpPages_DoesNotTouchCellsOfAPreviousGame()
    {
        AddEmptyPages(16);
        _fixture.Storage.QueuePageCleanup(_cell);
        var pages = _fixture.Pages(_cell).Length;

        _fixture.Storage.DiscardPageCleanup();
        _fixture.Storage.CleanUpPages();

        Assert.That(_fixture.Pages(_cell), Has.Length.EqualTo(pages));
    }

    [Test]
    public void KeepPages_RefusesToDropAPageThatHoldsItems()
    {
        Store("bread");
        var view = _fixture.Storage.ReadCell(_cell)!.View;

        Assert.That(BasicCellHandler.Instance.KeepPages(_cell, new[] { 0 }), Is.False);

        Assert.That(BasicCellHandler.Instance.IsCurrent(_cell, view), Is.True);
    }

    private void AddEmptyPages(int count)
    {
        for (var index = 0; index < count; index++)
            Assert.That(CellPages.TryAppendStripPage(_cell, PageGeometry.Strip(new BoundingSize(2, 2), 16)), Is.True);
    }

    private GameItem[] Fill(string id, int count) => Enumerable.Range(0, count).Select(_ => Store(id)).ToArray();

    private GameItem Store(string id)
    {
        var item = new GameItem(id);
        new GameGridInventory().Place(item);
        Assert.That(_fixture.Store(_terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        return item;
    }

    private void Take(GameItem item)
    {
        var access = new ExternalAccessScope(root => CellPages.CellOfStored(root, out _), _ => true,
            _fixture.Storage.QueuePageCleanup, () => 0, () => true, _ => { });
        var api = new NetworkStorageFacade(_fixture.Storage, _terminal, access, new ApiThread(), _ => { }, () => true);
        var counter = Counter();
        Assert.That(api.Extract(StorageService.Identify(item)!, 1, counter, Actionable.Modulate, ActionSource.OfMod("test")).Status,
            Is.EqualTo(StorageStatus.Done));
        Assert.That(counter.childItems, Has.Count.EqualTo(1));
    }

    private void Export(GameItem item)
    {
        var counter = Counter();
        using (var session = _fixture.Storage.BeginExport(_terminal, new TransferOperation(1, "export", 1)))
            Assert.That(session.Export(StorageService.Identify(item)!, counter, 1, 1).Pieces, Is.EqualTo(1));
        Assert.That(item.parentInventory, Is.SameAs(counter));
    }

    private static GameGridInventory Counter()
    {
        var counter = new GameGridInventory { Visible = true };
        counter.SlotSearch = item => new SlotMarker(counter, item, capacity: item.unitCount);
        return counter;
    }
}
