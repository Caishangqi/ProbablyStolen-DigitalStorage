using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Slots;

[TestFixture]
public sealed class SlotGestureArbiterTests
{
    private static readonly SlotInputGate Open = new(true, true, false, false);

    private static SlotGesture Click(SlotGestureArbiter arbiter, SlotPointerButton button, int slot, string? id, double time,
        bool shift = false, int generation = 1)
    {
        Assert.That(arbiter.Press(button, slot, id, generation, Open), Is.True);
        return arbiter.Release(button, slot, id, generation, Open, shift, time);
    }

    [Test]
    public void SingleClick_SelectsAndIsReportedOnce()
    {
        var arbiter = new SlotGestureArbiter();

        Assert.That(Click(arbiter, SlotPointerButton.Left, 2, "a", 1.0), Is.EqualTo(SlotGesture.Select));
        Assert.That(arbiter.Release(SlotPointerButton.Left, 2, "a", 1, Open, false, 1.0), Is.EqualTo(SlotGesture.None));
    }

    [Test]
    public void DoubleClick_ConfiguresOnlyWithinTheInterval()
    {
        var arbiter = new SlotGestureArbiter(doubleClickSeconds: 0.3);

        Assert.That(Click(arbiter, SlotPointerButton.Left, 2, "a", 1.0), Is.EqualTo(SlotGesture.Select));
        Assert.That(Click(arbiter, SlotPointerButton.Left, 2, "a", 1.2), Is.EqualTo(SlotGesture.Configure));
        Assert.That(Click(arbiter, SlotPointerButton.Left, 2, "a", 2.0), Is.EqualTo(SlotGesture.Select));
        Assert.That(Click(arbiter, SlotPointerButton.Left, 2, "a", 2.5), Is.EqualTo(SlotGesture.Select), "too slow");
        Assert.That(Click(arbiter, SlotPointerButton.Left, 3, "b", 2.6), Is.EqualTo(SlotGesture.Select), "another slot");
    }

    [Test]
    public void DoubleClickOnAnEmptySlot_Configures()
    {
        var arbiter = new SlotGestureArbiter();

        Click(arbiter, SlotPointerButton.Left, 5, null, 1.0);

        Assert.That(Click(arbiter, SlotPointerButton.Left, 5, null, 1.1), Is.EqualTo(SlotGesture.Configure));
    }

    [Test]
    public void ContentChangeBetweenClicks_DoesNotDoubleClick()
    {
        var arbiter = new SlotGestureArbiter();

        Click(arbiter, SlotPointerButton.Left, 2, "a", 1.0);

        Assert.That(Click(arbiter, SlotPointerButton.Left, 2, "b", 1.1), Is.EqualTo(SlotGesture.Select));
    }

    [Test]
    public void RightClick_DeletesAndShiftRightClearsLinkOnlyWhenOffered()
    {
        var plain = new SlotGestureArbiter();
        var bus = new SlotGestureArbiter(offersClearLink: true);

        Assert.That(Click(plain, SlotPointerButton.Right, 1, "a", 1, shift: true), Is.EqualTo(SlotGesture.Delete));
        Assert.That(Click(bus, SlotPointerButton.Right, 1, "a", 1), Is.EqualTo(SlotGesture.Delete));
        Assert.That(Click(bus, SlotPointerButton.Right, 1, "a", 1, shift: true), Is.EqualTo(SlotGesture.ClearLink));
    }

    [Test]
    public void MiddleClick_Duplicates()
    {
        Assert.That(Click(new SlotGestureArbiter(), SlotPointerButton.Middle, 1, "a", 1), Is.EqualTo(SlotGesture.Duplicate));
    }

    [Test]
    public void Drag_MovesAndNeverCountsAsAClick()
    {
        var arbiter = new SlotGestureArbiter();
        Click(arbiter, SlotPointerButton.Left, 4, "a", 1.0);

        arbiter.Press(SlotPointerButton.Left, 4, "a", 1, Open);
        arbiter.Move(6);
        Assert.That(arbiter.IsDragging, Is.True);
        Assert.That(arbiter.Release(SlotPointerButton.Left, 6, "a", 1, Open, false, 1.1), Is.EqualTo(SlotGesture.Move));
        Assert.That(Click(arbiter, SlotPointerButton.Left, 4, "a", 1.2), Is.EqualTo(SlotGesture.Select), "a drag clears the first click");
    }

    [Test]
    public void DragBackToTheSourceSlot_DoesNothing()
    {
        var arbiter = new SlotGestureArbiter();
        arbiter.Press(SlotPointerButton.Left, 4, "a", 1, Open);
        arbiter.Move(6);
        arbiter.Move(4);

        Assert.That(arbiter.Release(SlotPointerButton.Left, 4, "a", 1, Open, false, 1), Is.EqualTo(SlotGesture.None));
    }

    [Test]
    public void DragOutsideTheGrid_DoesNothing()
    {
        var arbiter = new SlotGestureArbiter();
        arbiter.Press(SlotPointerButton.Left, 4, "a", 1, Open);
        arbiter.Move(-1);

        Assert.That(arbiter.Release(SlotPointerButton.Left, -1, "a", 1, Open, false, 1), Is.EqualTo(SlotGesture.None));
    }

    [Test]
    public void EmptySlot_CannotBeDragged()
    {
        var arbiter = new SlotGestureArbiter();
        arbiter.Press(SlotPointerButton.Left, 4, null, 1, Open);
        arbiter.Move(6);

        Assert.That(arbiter.IsDragging, Is.False);
        Assert.That(arbiter.Release(SlotPointerButton.Left, 6, null, 1, Open, false, 1), Is.EqualTo(SlotGesture.None));
    }

    [Test]
    public void GenerationOrIdentityChange_DropsThePress()
    {
        var arbiter = new SlotGestureArbiter();
        arbiter.Press(SlotPointerButton.Right, 1, "a", 7, Open);
        Assert.That(arbiter.Release(SlotPointerButton.Right, 1, "a", 8, Open, false, 1), Is.EqualTo(SlotGesture.None));

        arbiter.Press(SlotPointerButton.Middle, 1, "a", 7, Open);
        Assert.That(arbiter.Release(SlotPointerButton.Middle, 1, "b", 7, Open, false, 1), Is.EqualTo(SlotGesture.None));
    }

    [Test]
    public void DifferentReleaseButtonOrSlot_DoesNothing()
    {
        var arbiter = new SlotGestureArbiter();
        arbiter.Press(SlotPointerButton.Right, 1, "a", 1, Open);
        Assert.That(arbiter.Release(SlotPointerButton.Left, 1, "a", 1, Open, false, 1), Is.EqualTo(SlotGesture.None));

        arbiter.Press(SlotPointerButton.Right, 1, "a", 1, Open);
        Assert.That(arbiter.Release(SlotPointerButton.Right, 2, "a", 1, Open, false, 1), Is.EqualTo(SlotGesture.None));
    }

    [TestCase(false, true, false, false)]
    [TestCase(true, false, false, false)]
    [TestCase(true, true, true, false)]
    [TestCase(true, true, false, true)]
    public void ClosedGate_RefusesPressAndCancelsRelease(bool visible, bool session, bool nativeDrag, bool conflict)
    {
        var closed = new SlotInputGate(visible, session, nativeDrag, conflict);
        var arbiter = new SlotGestureArbiter();

        Assert.That(arbiter.Press(SlotPointerButton.Left, 1, "a", 1, closed), Is.False);
        Assert.That(arbiter.Press(SlotPointerButton.Left, 1, "a", 1, Open), Is.True);
        Assert.That(arbiter.Release(SlotPointerButton.Left, 1, "a", 1, closed, false, 1), Is.EqualTo(SlotGesture.None));
        Assert.That(arbiter.IsPressed, Is.False);
    }

    [Test]
    public void PressOutsideTheGrid_IsRefused()
    {
        Assert.That(new SlotGestureArbiter().Press(SlotPointerButton.Left, -1, null, 1, Open), Is.False);
    }

    [TestCase(SlotPointerButton.Left)]
    [TestCase(SlotPointerButton.Right)]
    [TestCase(SlotPointerButton.Middle)]
    public void Back_CancelsAnActivePressBeforeRelease(SlotPointerButton button)
    {
        var arbiter = new SlotGestureArbiter();
        var back = new SlotPointerBackCoordinator(arbiter, new SlotSelection());
        arbiter.Press(button, 2, "a", 1, Open);

        Assert.That(back.HasActiveGesture, Is.True);
        Assert.That(back.Cancel(), Is.True);
        Assert.That(arbiter.Release(button, 2, "a", 1, Open, false, 1), Is.EqualTo(SlotGesture.None));
        Assert.That(back.Cancel(), Is.False, "nothing left for back to consume");
    }
}
