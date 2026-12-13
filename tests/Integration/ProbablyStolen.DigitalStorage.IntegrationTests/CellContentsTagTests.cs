using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class CellContentsTagTests
{
    [SetUp]
    public void SetUp() => NewSession();

    [TearDown]
    public void TearDown() => NewSession();

    [Test]
    public void BeforeSave_LoadedCell_RecordsEachRootWithItsType()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        var first = Root(fixture, cell, 1, 1);
        var second = Root(fixture, cell, 2, 2);
        second.unitCount = 3;

        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        CellContentsTag.BeforeSave();

        var record = Record(cell);
        Assert.That(record.Types, Is.EqualTo(new[] { Key(1), Key(2) }));
        Assert.That(record.Roots.Select(root => (root.Page, root.X, root.Type, root.Units, root.UniqueId)),
            Is.EqualTo(new[] { (1, 0, 0, 1, 1), (1, 1, 1, 3, 2) }));
        Assert.That(first.parentInventory, Is.SameAs(second.parentInventory));
    }

    [Test]
    public void LoadAfterAGameLoad_TakesUnchangedRootsFromTheRecord()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        Root(fixture, cell, 1, 1);
        Root(fixture, cell, 2, 2);
        Save(cell);
        NewSession();
        BasicCellHandler.Instance.Invalidate(cell);

        var before = CellReadProfile.Take();
        var view = BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        var reads = CellReadProfile.Take() - before;

        Assert.That(reads.Saved, Is.EqualTo(2));
        Assert.That(reads.ParseTicks, Is.Positive, "The record is read once for the cell.");
        Assert.That(reads.SavedTicks, Is.GreaterThanOrEqualTo(reads.ParseTicks));
        Assert.That(reads.FullTicks, Is.Zero, "No root is read from the item.");
        Assert.That(view.Usage.Types.Keys, Is.EquivalentTo(new[] { Key(1), Key(2) }));
        var writes = cell.TagWrites;
        CellContentsTag.BeforeSave();
        Assert.That(cell.TagWrites, Is.EqualTo(writes), "A record every root matched still describes the cell.");
    }

    [Test]
    public void ChangedRoot_IsReadFromTheItemAndTheRecordIsWrittenAgain()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        var changed = Root(fixture, cell, 1, 1);
        Root(fixture, cell, 2, 2);
        Save(cell);
        NewSession();
        BasicCellHandler.Instance.Invalidate(cell);
        changed.unitCount = 2;

        var before = CellReadProfile.Take();
        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        var reads = CellReadProfile.Take() - before;
        Assert.That(reads.Saved, Is.EqualTo(1));
        Assert.That(reads.FullTicks, Is.Positive, "The changed root is read from the item.");

        CellContentsTag.BeforeSave();
        Assert.That(Record(cell).Roots.Select(root => root.Units), Is.EqualTo(new[] { 2, 1 }));
    }

    [TestCase("garbage")]
    [TestCase("DSC9\t0000000000000000\n")]
    [TestCase("other layout")]
    public void UnusableRecord_IsIgnoredAndTheCellIsReadAsBefore(string text)
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        Root(fixture, cell, 1, 1);
        Save(cell);
        if (text == "other layout")
        {
            var record = Record(cell);
            text = new CellContentsRecord(record.LayoutHash + 1, record.Types, record.Roots).Format();
        }
        cell.ModifyTag(CellContentsTag.Tag, state => state.Enable().SetString(text));
        NewSession();
        BasicCellHandler.Instance.Invalidate(cell);

        var before = CellReadProfile.Take();
        var view = BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);

        Assert.That((CellReadProfile.Take() - before).Saved, Is.Zero);
        Assert.That(view.Usage.Types.Keys, Is.EqualTo(new[] { Key(1) }));
    }

    [Test]
    public void UnloadedCell_KeepsItsRecordUntilAPageChangesOutsideThisMod()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        var root = Root(fixture, cell, 1, 1);
        Save(cell);
        NewSession();

        BasicCellHandler.Instance.Invalidate(cell);
        CellContentsTag.BeforeSave();
        Assert.That(cell.IsTag(CellContentsTag.Tag), Is.True, "Dropping loaded contents changes nothing on the pages.");

        ChangeAmountNatively(fixture, cell, root);
        CellContentsTag.BeforeSave();
        Assert.That(cell.IsTag(CellContentsTag.Tag), Is.False, "A change the record did not follow drops it.");
    }

    [Test]
    public void NativePageChange_DropsTheHintForTheRestOfTheGame()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        var root = Root(fixture, cell, 1, 1);
        Root(fixture, cell, 2, 2);
        Save(cell);
        NewSession();
        BasicCellHandler.Instance.Invalidate(cell);

        ChangeAmountNatively(fixture, cell, root);
        root.unitCount = 1;
        var before = CellReadProfile.Take();
        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);

        Assert.That((CellReadProfile.Take() - before).Saved, Is.Zero);
    }

    [Test]
    public void ChangesWhileASaveIsDecoded_AreTheSavedStateAndKeepTheRecord()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        var root = Root(fixture, cell, 1, 1);
        Save(cell);
        NewSession();

        SaveManager.IsDecoding = true;
        try { ChangeAmountNatively(fixture, cell, root); }
        finally { SaveManager.IsDecoding = false; }
        root.unitCount = 1;
        CellContentsTag.BeforeSave();
        Assert.That(cell.IsTag(CellContentsTag.Tag), Is.True);

        BasicCellHandler.Instance.Invalidate(cell);
        var before = CellReadProfile.Take();
        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        Assert.That((CellReadProfile.Take() - before).Saved, Is.EqualTo(1));
    }

    [Test]
    public void StaleRecord_NeverMovesAnItemAsTheWrongType()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Reverse, completion: IoPortCompletionMode.Full);
        var drive = fixture.DriveCell!;
        var target = fixture.Left[0].childItem!;
        var root = Root(fixture, drive, 1, 61);
        Save(drive);
        NewSession();
        BasicCellHandler.Instance.Invalidate(drive);
        // A change no hook reported: the record still matches the root's place and plain fields.
        root.CanonicalIdentity = Key(3);

        var before = CellReadProfile.Take();
        fixture.Callback();
        Assert.That((CellReadProfile.Take() - before).Saved, Is.EqualTo(1));
        fixture.Callback();
        fixture.Callback();

        var everywhere = fixture.Roots(drive).Concat(fixture.Roots(target)).ToArray();
        Assert.That(everywhere, Is.EqualTo(new[] { root }), "The root is neither lost nor copied.");
        Assert.That(BasicCellHandler.Instance.TryGetContents(target, out _, out var usage) && usage.Contains(Key(1)), Is.False);
    }

    [TestCase("done")]
    [TestCase("queued")]
    [TestCase("refused")]
    [TestCase("rewritten")]
    public void Preparse_RecordReadOnAWorker_IsTakenOnlyWhenDoneForTheSameText(string state)
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        Root(fixture, cell, 1, 1);
        Root(fixture, cell, 2, 2);
        Save(cell);
        NewSession();
        BasicCellHandler.Instance.Invalidate(cell);
        var queued = new List<Action<CancellationToken>>();

        CellContentsTag.Preparse(new[] { cell }, "test", (_, work) =>
        {
            if (state == "refused") return false;
            if (state == "queued") queued.Add(work);
            else work(default);
            return true;
        });
        if (state == "rewritten")
        {
            var record = Record(cell);
            cell.ModifyTag(CellContentsTag.Tag, tag => tag.Enable().SetString(record.Format() + "\n"));
        }

        var before = CellReadProfile.Take();
        var view = BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        var reads = CellReadProfile.Take() - before;
        foreach (var work in queued) work(default);

        Assert.That(reads.Preparsed, Is.EqualTo(state == "done" ? 1 : 0));
        Assert.That(reads.Saved, Is.EqualTo(state == "rewritten" ? 0 : 2), "A record read here is used just the same.");
        Assert.That(view.Usage.Types.Keys, Is.EquivalentTo(new[] { Key(1), Key(2) }));
    }

    // The game changes a stored root's amount on its page, as nothing but this mod's moves should.
    private static void ChangeAmountNatively(IoPortTransferFixture fixture, GameItem cell, GameItem root)
    {
        var page = fixture.Pages(cell)[1];
        root.unitCount++;
        page.onSlotChangeAmountItemFunc?.Invoke(root, page, null);
    }

    private static GameItem Root(IoPortTransferFixture fixture, GameItem cell, int variant, int uniqueId)
    {
        var root = fixture.AddRoot(cell, uniqueId);
        root.CanonicalIdentity = Key(variant);
        return root;
    }

    private static ItemKey Key(int variant) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput("test.material",
        Array.Empty<string>(), Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>(),
        unitValue: variant));

    private static void Save(GameItem cell)
    {
        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        CellContentsTag.BeforeSave();
        Assert.That(cell.IsTag(CellContentsTag.Tag), Is.True);
    }

    private static CellContentsRecord Record(GameItem cell)
    {
        Assert.That(CellContentsRecord.TryParse(cell.GetTagReadonly(CellContentsTag.Tag).GetString(), out var record), Is.True);
        return record!;
    }

    // What a fresh load of the game starts with: no kept types and no parsed records.
    private static void NewSession()
    {
        StoredRootKeys.Clear();
        CellContentsTag.Clear();
    }
}
