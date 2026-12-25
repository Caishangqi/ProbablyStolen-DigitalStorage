using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class PageCompactionPlannerTests
{
    [TestCase(20, 15, false)]
    [TestCase(20, 16, true)]
    [TestCase(32, 15, false, Description = "A small cell only counts its empty pages.")]
    [TestCase(33, 8, false)]
    [TestCase(33, 9, true)]
    [TestCase(40, 10, true)]
    [TestCase(300, 15, false)]
    [TestCase(300, 16, true)]
    public void IsDue_NeedsManyEmptyPagesOrAQuarterOfALargerCell(int pages, int empty, bool due)
    {
        // Page 0 is the anchor, which holds nothing and never counts as an empty page.
        var counts = Enumerable.Range(0, pages).Select(page => page <= empty ? 0 : 1).ToArray();

        var plan = PageCompactionPlanner.Plan(Parse($"A;S1x1x16*{pages - 1}"), counts);

        Assert.That(plan.Removed, Has.Count.EqualTo(empty));
        Assert.That(plan.IsDue, Is.EqualTo(due));
    }

    private static LayoutDescriptor Parse(string text)
    {
        Assert.That(LayoutDescriptor.TryParse(text, out var descriptor), Is.True);
        return descriptor!;
    }

    [Test]
    public void MiddlePage_IsRemovedAndOrderIsKept()
    {
        var plan = PageCompactionPlanner.Plan(Parse("A;S1x1x16;S2x2x16;S3x3x16"), new[] { 0, 4, 0, 1 });

        Assert.That(plan.Kept, Is.EqualTo(new[] { 0, 1, 3 }));
        Assert.That(plan.Removed, Is.EqualTo(new[] { 2 }));
        Assert.That(plan.After.Format(), Is.EqualTo("A;S1x1x16;S3x3x16"));
    }

    [Test]
    public void LastPage_IsRemoved()
    {
        var plan = PageCompactionPlanner.Plan(Parse("A;S1x1x16*2"), new[] { 0, 3, 0 });

        Assert.That(plan.After.Format(), Is.EqualTo("A;S1x1x16"));
    }

    [Test]
    public void AllEmpty_ShrinksToTheAnchor()
    {
        var plan = PageCompactionPlanner.Plan(Parse("A;L*2;S1x1x16"), new[] { 0, 0, 0, 0 });

        Assert.That(plan.Kept, Is.EqualTo(new[] { 0 }));
        Assert.That(plan.After.Format(), Is.EqualTo("A"));
    }

    [Test]
    public void AnchorStaysEvenWhenItHoldsRootsOrIsEmpty()
    {
        var noWork = PageCompactionPlanner.Plan(Parse("A;S1x1x16"), new[] { 2, 1 });

        Assert.That(noWork.HasWork, Is.False);
        Assert.That(noWork.Kept, Is.EqualTo(new[] { 0, 1 }));
        Assert.That(PageCompactionPlanner.Plan(Parse("A"), new[] { 0 }).HasWork, Is.False);
    }

    [Test]
    public void MismatchedCounts_AreRejected()
    {
        Assert.Throws<ArgumentException>(new Action(() => PageCompactionPlanner.Plan(Parse("A;L"), new[] { 0 })));
        Assert.Throws<ArgumentException>(new Action(() => PageCompactionPlanner.Plan(Parse("A;L"), new[] { 0, -1 })));
    }
}
