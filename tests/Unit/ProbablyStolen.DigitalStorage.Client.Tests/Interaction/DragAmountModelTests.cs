using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Interaction;

[TestFixture]
public sealed class DragAmountModelTests
{
    [TestCase(false, 1)]
    [TestCase(true, 11)]
    public void Begin_UsesRequestedStartingCount(bool allPieces, long expected)
    {
        var model = new DragAmountModel();
        Assert.That(model.Begin(11, allPieces), Is.True);
        Assert.That(model.RequestedPieces, Is.EqualTo(expected));
    }

    [Test]
    public void Halve_RoundsUpAndKeepsAtLeastOnePiece()
    {
        var model = new DragAmountModel();
        Assert.That(model.Begin(89, allPieces: true), Is.True);
        Assert.That(model.Halve(89), Is.EqualTo(45));

        Assert.That(model.Begin(11, allPieces: true), Is.True);
        Assert.That(model.Halve(11), Is.EqualTo(6));
        Assert.That(model.ApplyWheel(-1, 11, DragAmountModel.Pieces), Is.EqualTo(5));
        Assert.That(model.Begin(11, allPieces: false), Is.True);
        Assert.That(model.Halve(11), Is.EqualTo(1));
    }

    [Test]
    public void Wheel_AdjustsOnePiecePerStepAndClampsToLiveAvailability()
    {
        var model = new DragAmountModel();
        model.Begin(5, allPieces: false);
        Assert.That(model.ApplyWheel(1, 5, DragAmountModel.Pieces), Is.EqualTo(2));
        Assert.That(model.ApplyWheel(-1, 5, DragAmountModel.Pieces), Is.EqualTo(1));
        Assert.That(model.ApplyWheel(-10, 5, DragAmountModel.Pieces), Is.EqualTo(1));
        Assert.That(model.ApplyWheel(100, 5, DragAmountModel.Pieces), Is.EqualTo(5));
        Assert.That(model.ApplyWheel(0, 3, DragAmountModel.Pieces), Is.EqualTo(3));
    }

    [Test]
    public void Wheel_DoesNotOverflowAtLongMaximum()
    {
        var model = new DragAmountModel();
        model.Begin(long.MaxValue, allPieces: true);
        Assert.That(model.ApplyWheel(1, long.MaxValue, DragAmountModel.Pieces), Is.EqualTo(long.MaxValue));
        Assert.That(model.Halve(long.MaxValue), Is.EqualTo(long.MaxValue / 2 + 1));
    }

    [Test]
    public void ZeroAvailability_EndsTheDragAndRejectsEmptyStarts()
    {
        var model = new DragAmountModel();
        Assert.That(model.Begin(0, allPieces: false), Is.False);
        Assert.That(model.Begin(-1, allPieces: true), Is.False);
        Assert.That(model.Begin(1, allPieces: false), Is.True);
        Assert.That(model.ApplyWheel(1, 0, DragAmountModel.Pieces), Is.Zero);
        Assert.That(model.IsActive, Is.False);
    }

    [Test]
    public void End_ResetsTheRequestForTheNextDrag()
    {
        var model = new DragAmountModel();
        model.Begin(10, allPieces: true);
        model.Halve(10);
        model.End();
        Assert.That(model.RequestedPieces, Is.Zero);
        Assert.That(model.Begin(7, allPieces: false), Is.True);
        Assert.That(model.RequestedPieces, Is.EqualTo(1));
    }

    [Test]
    public void FluidWheel_StepsInTheUnitTheLabelShows()
    {
        var model = new DragAmountModel();
        model.Begin(5_000_000, allPieces: true);
        Func<long, long> litres = FluidAmountSteps.StepOf;

        Assert.That(model.RequestedPieces, Is.EqualTo(5_000_000), "A fluid drag starts with everything.");
        Assert.That(model.Halve(5_000_000), Is.EqualTo(2_500_000));
        Assert.That(model.ApplyWheel(1, 5_000_000, litres), Is.EqualTo(2_510_000));
        Assert.That(model.ApplyWheel(-2, 5_000_000, litres), Is.EqualTo(2_490_000));
        Assert.That(model.ApplyWheel(1, 5_000_000, litres), Is.EqualTo(2_500_000));
    }

    [Test]
    public void FluidWheel_CrossesUnitBoundariesOneSmallerStepAtATime()
    {
        var model = new DragAmountModel();
        model.Begin(1_000_000, allPieces: true);
        Func<long, long> litres = FluidAmountSteps.StepOf;

        Assert.That(model.ApplyWheel(-1, 1_000_000, litres), Is.EqualTo(999_000), "Below 1 L the step is 1 mL.");
        Assert.That(model.ApplyWheel(1, 1_000_000, litres), Is.EqualTo(1_000_000));
        Assert.That(model.ApplyWheel(1, 1_005_000, litres), Is.EqualTo(1_005_000), "The last notch stops at what is there.");
    }

    [Test]
    public void FluidHalve_RoundsUpAndNeverReachesZero()
    {
        var model = new DragAmountModel();
        model.Begin(3, allPieces: true);

        Assert.That(model.Halve(3), Is.EqualTo(2));
        Assert.That(model.Halve(3), Is.EqualTo(1));
        Assert.That(model.Halve(3), Is.EqualTo(1));
        Assert.That(model.ApplyWheel(-5, 3, FluidAmountSteps.StepOf), Is.EqualTo(1));
    }

    [Test]
    public void ApplyWheel_RefusesBadSteps()
    {
        var model = new DragAmountModel();
        model.Begin(10, allPieces: false);

        Assert.Throws<ArgumentNullException>(new Action(() => model.ApplyWheel(1, 10, null!)));
        Assert.Throws<InvalidOperationException>(new Action(() => model.ApplyWheel(1, 10, _ => 0)));
    }
}
