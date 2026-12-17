using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class CellViewTests
{
    private static readonly ItemKey Apple = new("item.apple");
    private static readonly ItemKey Pear = new("item.pear");
    private static readonly BoundingSize TwoByTwo = new(2, 2);

    private static CellView Empty(params PageView[] extra) => new(
        CellRules.For(StorageTier.All[0]), StorageTier.All[0].GetTotalTypes(), CellTypeLimit.BasePartitionRuleLimit,
        new[] { PageView.Unslotted(PageGeometry.Anchor, 0) }.Concat(extra), new CellUsage(), CellPartition.Unfiltered);

    [Test]
    public void Usage_CountsUnitsAndAreaUnitsPerType()
    {
        var usage = new CellUsage();

        usage.Add(Apple, 3, CellUsage.AreaOf(TwoByTwo, 3));
        usage.Add(Apple, 1, CellUsage.AreaOf(TwoByTwo, 1));
        usage.Add(Pear, 5, CellUsage.AreaOf(new BoundingSize(1, 1), 5));

        Assert.That(usage.TypeCount, Is.EqualTo(2));
        Assert.That(usage.Get(Apple).Units, Is.EqualTo(4));
        Assert.That(usage.Get(Apple).AreaUnits, Is.EqualTo(16));
        Assert.That(usage.AreaUnits, Is.EqualTo(21));
    }

    [Test]
    public void Usage_ReleasesATypeWhenItsLastRootLeaves()
    {
        var usage = new CellUsage();
        usage.Add(Apple, 2, 8);
        usage.Add(Apple, 1, 4);

        usage.Remove(Apple, 2, 8);
        Assert.That(usage.Contains(Apple), Is.True);
        usage.Remove(Apple, 1, 4);

        Assert.That(usage.Contains(Apple), Is.False);
        Assert.That(usage.TypeCount, Is.Zero);
        Assert.That(usage.AreaUnits, Is.Zero);
    }

    [Test]
    public void Usage_RejectsRemovingMoreThanStoredAndEmptyRoots()
    {
        var usage = new CellUsage();
        usage.Add(Apple, 1, 4);

        Assert.Throws<InvalidOperationException>(new Action(() => usage.Remove(Apple, 2, 8)));
        Assert.Throws<InvalidOperationException>(new Action(() => usage.Remove(Pear, 1, 1)));
        Assert.Throws<ArgumentException>(new Action(() => usage.Add(Apple, 0, 0)));
        Assert.That(usage.Get(Apple).Units, Is.EqualTo(1));
    }

    [Test]
    public void AreaOf_IsCheckedAndRejectsNegativeUnits()
    {
        Assert.That(CellUsage.AreaOf(new BoundingSize(12, 12), 3), Is.EqualTo(432));
        Assert.Throws<OverflowException>(new Action(() => CellUsage.AreaOf(new BoundingSize(12, 12), long.MaxValue)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => CellUsage.AreaOf(TwoByTwo, -1)));
    }

    [Test]
    public void RecordStoredAndRemoved_UpdateOnlyThatPageAndUsage()
    {
        var strip = PageView.Strip(StripLayout.PageFor(TwoByTwo), new[] { 0 });
        var other = PageView.Strip(StripLayout.PageFor(TwoByTwo), Array.Empty<int>());
        var view = Empty(strip, other);
        view.Usage.Add(Pear, 1, 4);

        view.RecordStored(1, 1, Apple, 2, TwoByTwo);

        Assert.That(strip.IsOccupied(1), Is.True);
        Assert.That(strip.FirstFreeSlot(), Is.EqualTo(2));
        Assert.That(other.IsEmpty, Is.True);
        Assert.That(view.TypeCount, Is.EqualTo(2));
        Assert.That(view.Usage.AreaUnits, Is.EqualTo(12));

        view.RecordRemoved(1, 1, Apple, 2, TwoByTwo);

        Assert.That(strip.IsOccupied(1), Is.False);
        Assert.That(view.Contains(Apple), Is.False);
        Assert.That(view.Usage.AreaUnits, Is.EqualTo(4));
    }

    [Test]
    public void RecordStored_FailsWithoutChangingStateOnAnOccupiedSlot()
    {
        var strip = PageView.Strip(StripLayout.PageFor(TwoByTwo), new[] { 0 });
        var view = Empty(strip);

        Assert.Throws<InvalidOperationException>(new Action(() => view.RecordStored(1, 0, Apple, 1, TwoByTwo)));
        Assert.That(view.Contains(Apple), Is.False);
        Assert.That(strip.RootCount, Is.EqualTo(1));
    }

    [Test]
    public void RecordRemoved_GivesBackWhatTheSlotCounted()
    {
        var view = Empty(PageView.Strip(StripLayout.PageFor(TwoByTwo), Array.Empty<int>()));
        view.RecordStored(1, 0, Apple, 5, TwoByTwo);
        view.RecordStored(1, 1, Apple, 2, TwoByTwo);

        // The root lost two units and nothing reported it.
        view.RecordRemoved(1, 0, Apple, 3, TwoByTwo);

        Assert.That(view.Usage.Get(Apple).Units, Is.EqualTo(2));
        Assert.That(view.Usage.Get(Apple).Pieces, Is.EqualTo(1));
        Assert.That(view.Usage.AreaUnits, Is.EqualTo(8));
    }

    [Test]
    public void RecordUnitsRemoved_LeavesTheSlotCountingTheRemainder()
    {
        var view = Empty(PageView.Strip(StripLayout.PageFor(TwoByTwo), Array.Empty<int>()));
        view.RecordStored(1, 0, Apple, 5, TwoByTwo);

        view.RecordUnitsRemoved(1, 0, Apple, removed: 1, remaining: 2, TwoByTwo);

        Assert.That(view.Pages[1].UnitsAt(0), Is.EqualTo(2));
        Assert.That(view.Usage.Get(Apple).Units, Is.EqualTo(2));
        Assert.That(view.Usage.Get(Apple).Pieces, Is.EqualTo(1));
        Assert.That(view.Usage.AreaUnits, Is.EqualTo(8));
    }

    [Test]
    public void RecordUnitsRemoved_FromALegacyPageTakesTheRemovedUnits()
    {
        var view = Empty(PageView.Unslotted(PageGeometry.Legacy, 1));
        view.Usage.Add(Apple, 3, 12);

        view.RecordUnitsRemoved(1, -1, Apple, removed: 1, remaining: 2, TwoByTwo);

        Assert.That(view.Usage.Get(Apple).Units, Is.EqualTo(2));
    }

    [Test]
    public void Recount_MovesOneSlotAndStopsCountingARootWithoutAType()
    {
        var page = PageView.Strip(StripLayout.PageFor(TwoByTwo), new[] { (0, (ItemKey?)Apple, 2L), (1, (ItemKey?)Apple, 3L) });
        var usage = new CellUsage();
        usage.Add(Apple, 2, 8);
        usage.Add(Apple, 3, 12);

        page.Recount(0, Pear, 4, usage);

        Assert.That((usage.Get(Apple).Units, usage.Get(Pear).Units, usage.AreaUnits), Is.EqualTo((3L, 4L, 28L)));

        page.Recount(0, null, 0, usage);

        Assert.That((page.IsOccupied(0), page.KeyAt(0), page.UnitsAt(0)), Is.EqualTo((true, (ItemKey?)null, 0L)));
        Assert.That((usage.TypeCount, usage.AreaUnits, page.RootCount), Is.EqualTo((1, 12L, 2)));
        Assert.Throws<InvalidOperationException>(new Action(() => page.Recount(0, Pear, 1, usage)));
    }

    [Test]
    public void Strip_RejectsATypeWithoutUnitsAndUnitsWithoutAType()
    {
        var geometry = StripLayout.PageFor(TwoByTwo);
        Assert.Throws<ArgumentException>(new Action(() => PageView.Strip(geometry, new[] { (0, (ItemKey?)Apple, 0L) })));
        Assert.Throws<ArgumentException>(new Action(() => PageView.Strip(geometry, new[] { (0, (ItemKey?)null, 1L) })));
    }

    [Test]
    public void RecordRemoved_FromALegacyPageCountsRoots()
    {
        var legacy = PageView.Unslotted(PageGeometry.Legacy, 2);
        var view = Empty(legacy);
        view.Usage.Add(Apple, 2, 8);

        view.RecordRemoved(1, -1, Apple, 1, TwoByTwo);

        Assert.That(legacy.RootCount, Is.EqualTo(1));
        Assert.That(view.Usage.Get(Apple).Units, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(new Action(() => view.RecordRemoved(1, 0, Apple, 1, TwoByTwo)));
        Assert.That(view.Usage.Get(Apple).Units, Is.EqualTo(1), "A failed page release restores usage.");
    }

    [Test]
    public void ChainOf_GroupsStripPagesBySlotSizeWhateverTheirSlotCount()
    {
        var view = Empty(
            PageView.Strip(PageGeometry.Strip(TwoByTwo, 8), Array.Empty<int>()),
            PageView.Unslotted(PageGeometry.Legacy, 0),
            PageView.Strip(StripLayout.PageFor(new BoundingSize(1, 1)), Array.Empty<int>()));

        var appended = view.AppendPage(StripLayout.PageFor(TwoByTwo));

        Assert.That(appended, Is.EqualTo(4));
        Assert.That(view.ChainOf(TwoByTwo), Is.EqualTo(new[] { 1, 4 }));
        Assert.That(view.ChainOf(new BoundingSize(1, 1)), Is.EqualTo(new[] { 3 }));
        Assert.That(view.ChainOf(new BoundingSize(3, 3)), Is.Empty);
        Assert.Throws<ArgumentException>(new Action(() => view.AppendPage(PageGeometry.Anchor)));
    }

    [Test]
    public void Constructor_RequiresTheAnchorFirstAndOnlyFirst()
    {
        var rules = CellRules.For(StorageTier.All[0]);
        var legacy = PageView.Unslotted(PageGeometry.Legacy, 0);
        var anchor = PageView.Unslotted(PageGeometry.Anchor, 0);

        Assert.Throws<ArgumentException>(new Action(() =>
            _ = new CellView(rules, rules.Tier.GetTotalTypes(), CellTypeLimit.BasePartitionRuleLimit, new[] { legacy }, new CellUsage(), CellPartition.Unfiltered)));
        Assert.Throws<ArgumentException>(new Action(() =>
            _ = new CellView(rules, rules.Tier.GetTotalTypes(), CellTypeLimit.BasePartitionRuleLimit, new[] { anchor, anchor }, new CellUsage(), CellPartition.Unfiltered)));
        Assert.Throws<ArgumentException>(new Action(() =>
            _ = new CellView(rules, 0, CellTypeLimit.BasePartitionRuleLimit, new[] { anchor }, new CellUsage(), CellPartition.Unfiltered)));
    }

    [Test]
    public void PageViews_RejectSlotsOutsideThePageAndWrongKinds()
    {
        Assert.Throws<ArgumentException>(new Action(() => PageView.Strip(StripLayout.PageFor(TwoByTwo), new[] { 16 })));
        Assert.Throws<ArgumentException>(new Action(() => PageView.Strip(StripLayout.PageFor(TwoByTwo), new[] { 1, 1 })));
        Assert.Throws<ArgumentException>(new Action(() => PageView.Strip(PageGeometry.Legacy, Array.Empty<int>())));
        Assert.Throws<ArgumentException>(new Action(() => PageView.Unslotted(StripLayout.PageFor(TwoByTwo), 0)));
        Assert.Throws<ArgumentException>(new Action(() => PageView.Unslotted(PageGeometry.Legacy, -1)));
    }

    [Test]
    public void CellRules_EveryTierAppendsUpToTheRestorableLimit()
    {
        Assert.That(StorageTier.All.Select(tier => CellRules.For(tier).MaxPages),
            Is.All.EqualTo(LayoutDescriptor.MaxPages));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new CellRules(StorageTier.All[0], 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new CellRules(StorageTier.All[0], 32769)));
    }

    [Test]
    public void SlotKeys_FollowStoredAndRemovedRoots()
    {
        var view = Empty(PageView.Strip(PageGeometry.Strip(TwoByTwo, 4), Array.Empty<int>()),
            PageView.Strip(PageGeometry.Strip(TwoByTwo, 4), Array.Empty<int>()));

        view.RecordStored(1, 0, Apple, 1, TwoByTwo);
        view.RecordStored(1, 2, Pear, 1, TwoByTwo);
        Assert.That(view.KeyAt(1, 0), Is.EqualTo(Apple));
        Assert.That(view.KeyAt(1, 2), Is.EqualTo(Pear));
        Assert.That(view.KeyAt(1, 1), Is.Null);

        view.RecordRemoved(1, 0, Apple, 1, TwoByTwo);
        Assert.That(view.KeyAt(1, 0), Is.Null);
        Assert.That(view.KeyAt(0, 0), Is.Null);
    }

    [Test]
    public void SlotKeys_ComeFromTheStripProjectionAndStayOutOfClones()
    {
        var page = PageView.Strip(PageGeometry.Strip(TwoByTwo, 4), new[] { (1, (ItemKey?)Apple, 1L), (3, (ItemKey?)null, 0L) });
        var usage = new CellUsage();
        usage.Add(Apple, 1, CellUsage.AreaOf(TwoByTwo, 1));
        usage.Add(Pear, 1, CellUsage.AreaOf(TwoByTwo, 1));
        var view = new CellView(CellRules.For(StorageTier.All[0]), StorageTier.All[0].GetTotalTypes(), CellTypeLimit.BasePartitionRuleLimit,
            new[] { PageView.Unslotted(PageGeometry.Anchor, 0), page }, usage, CellPartition.Unfiltered);

        var copy = view.Clone();
        Assert.That((copy.StorageTypeLimit, copy.PartitionRuleLimit), Is.EqualTo((256, 128)));
        copy.RecordRemoved(1, 1, Apple, 1, TwoByTwo);
        copy.RecordStored(1, 0, Pear, 1, TwoByTwo);

        Assert.That(view.KeyAt(1, 1), Is.EqualTo(Apple));
        Assert.That(view.KeyAt(1, 3), Is.Null, "an unknown key stays unknown");
        Assert.That(view.KeyAt(1, 0), Is.Null);
        Assert.That(copy.KeyAt(1, 0), Is.EqualTo(Pear));
    }

}
