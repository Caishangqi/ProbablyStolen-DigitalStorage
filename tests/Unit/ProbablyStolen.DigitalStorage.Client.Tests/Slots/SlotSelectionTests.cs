using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Slots;

[TestFixture]
public sealed class SlotSelectionTests
{
    // Four slots in a row, each 10 units wide.
    private static readonly IReadOnlyList<DragSelectionCandidate<int>> Row = new[]
    {
        new DragSelectionCandidate<int>(0, new PointerRectangle(0, 0, 10, 10), 0),
        new DragSelectionCandidate<int>(1, new PointerRectangle(10, 0, 20, 10), 1),
        new DragSelectionCandidate<int>(2, new PointerRectangle(20, 0, 30, 10), 2),
        new DragSelectionCandidate<int>(3, new PointerRectangle(30, 0, 40, 10), 3),
    };

    [Test]
    public void Select_KeepsExactlyOneSlot()
    {
        var selection = new SlotSelection();
        selection.Select(2);
        selection.Select(3);

        Assert.That(selection.Selected, Is.EqualTo(new[] { 3 }));
        Assert.That((selection.Single, selection.IsMultiple), Is.EqualTo((3, false)));
    }

    [Test]
    public void Marquee_SelectsIntersectedSlotsAndKeepsThemAfterCompletion()
    {
        var selection = new SlotSelection();
        selection.Select(0);

        Assert.That(selection.BeginMarquee(new PointerPoint(12, 2), 5), Is.True);
        Assert.That(selection.Selected, Is.Empty, "a marquee replaces the previous selection");
        Assert.That(selection.UpdateMarquee(new PointerPoint(25, 8), Row, 5), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(selection.CompleteMarquee(new PointerPoint(25, 8), Row, 5), Is.EqualTo(new[] { 1, 2 }));
        Assert.That((selection.IsMarqueeActive, selection.IsMultiple, selection.Single), Is.EqualTo((false, true, -1)));
    }

    [TestCase(32, new[] { 1, 2, 3 })]
    [TestCase(18, new[] { 1 })]
    [TestCase(12, new int[0])]
    public void Marquee_UsesReleasePositionForTheCompletedSelection(int releaseX, int[] expected)
    {
        var selection = new SlotSelection();
        selection.BeginMarquee(new PointerPoint(12, 2), 5);
        Assert.That(selection.UpdateMarquee(new PointerPoint(25, 8), Row, 5), Is.EqualTo(new[] { 1, 2 }));

        Assert.That(selection.CompleteMarquee(new PointerPoint(releaseX, 8), Row, 5), Is.EqualTo(expected));
        Assert.That(selection.Selected, Is.EqualTo(expected));
        Assert.That(selection.IsMarqueeActive, Is.False);
    }

    [Test]
    public void Marquee_LayoutChangeAtReleaseClearsThePreview()
    {
        var selection = new SlotSelection();
        selection.BeginMarquee(new PointerPoint(12, 2), 5);
        selection.UpdateMarquee(new PointerPoint(25, 8), Row, 5);

        Assert.That(selection.CompleteMarquee(new PointerPoint(32, 8), Row, 6), Is.Empty);
        Assert.That(selection.Selected, Is.Empty);
        Assert.That(selection.IsMarqueeActive, Is.False);
    }

    [Test]
    public void MarqueeOnAnotherLayoutRevision_IsCancelled()
    {
        var selection = new SlotSelection();
        selection.BeginMarquee(new PointerPoint(0, 0), 5);

        Assert.That(selection.UpdateMarquee(new PointerPoint(40, 10), Row, 6), Is.Empty);
        Assert.That(selection.IsMarqueeActive, Is.False);
    }

    [Test]
    public void CancelMarquee_ReportsWhetherOneWasActive()
    {
        var selection = new SlotSelection();
        Assert.That(selection.CancelMarquee(), Is.False);

        selection.BeginMarquee(new PointerPoint(0, 0), 1);
        selection.UpdateMarquee(new PointerPoint(40, 10), Row, 1);

        Assert.That(selection.CancelMarquee(), Is.True);
        Assert.That(selection.Count, Is.Zero);
    }

    [Test]
    public void Retain_DropsSlotsThatNoLongerQualify()
    {
        var selection = new SlotSelection();
        selection.BeginMarquee(new PointerPoint(0, 0), 1);
        selection.CompleteMarquee(new PointerPoint(40, 10), Row, 1);

        selection.Retain(slot => slot % 2 == 0);

        Assert.That(selection.Selected, Is.EqualTo(new[] { 0, 2 }));
    }

    [Test]
    public void Back_CancelsAnActiveMarquee()
    {
        var selection = new SlotSelection();
        var back = new SlotPointerBackCoordinator(new SlotGestureArbiter(), selection);
        selection.BeginMarquee(new PointerPoint(0, 0), 1);

        Assert.That(back.Cancel(), Is.True);
        Assert.That(selection.IsMarqueeActive, Is.False);
    }
}
