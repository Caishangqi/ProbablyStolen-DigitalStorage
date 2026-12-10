using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class TerminalFirstLoadTests
{
    [TestCase(TerminalLoadStage.Icons)]
    [TestCase(TerminalLoadStage.Slots)]
    public void Advance_BudgetExhausted_ReportsOnlyCompletedStepsAndCommitsOnce(TerminalLoadStage stage)
    {
        long tick = 0;
        var commits = 0;
        using var load = new TerminalFirstLoad(Steps(), () => { commits++; return true; }, () => tick, () => 2);
        load.Advance(() => true);
        Assert.That(load.Progress.Stage, Is.EqualTo(stage));
        Assert.That(load.Progress.Completed, Is.EqualTo(2));
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Pending));
        Assert.That(commits, Is.Zero);

        load.Advance(() => true);
        load.Advance(() => true);
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Complete));
        Assert.That(commits, Is.EqualTo(1));
        Assert.That(load.LongestSlice, Is.EqualTo(2));
        Assert.That(load.TicksFor(stage), Is.EqualTo(3));
        Assert.That(load.Slices, Is.EqualTo(2));
        Assert.That(load.BusyTicks, Is.EqualTo(3));
        Assert.That(load.ElapsedTicks, Is.EqualTo(3));

        IEnumerable<TerminalLoadProgress> Steps()
        {
            for (var i = 1; i <= 3; i++)
            {
                tick++;
                yield return new TerminalLoadProgress(stage, i, 3);
            }
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Advance_LastSlotYieldsBeforeLayoutAndCanStillBeCancelled(bool current)
    {
        var commits = 0;
        using var load = new TerminalFirstLoad(new[] { new TerminalLoadProgress(TerminalLoadStage.Slots, 1, 1, yieldFrame: true) },
            () => { commits++; return true; }, () => 0, () => 100);
        load.Advance(() => true);
        Assert.That(load.Progress.Completed, Is.EqualTo(load.Progress.Total));
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Pending));
        Assert.That(commits, Is.Zero);

        load.Advance(() => current);
        Assert.That(load.State, Is.EqualTo(current ? TerminalLoadState.Complete : TerminalLoadState.Cancelled));
        Assert.That(commits, Is.EqualTo(current ? 1 : 0));
    }

    [Test]
    public void Advance_ReadsTheBudgetForEachSlice()
    {
        long tick = 0;
        long budget = 1;
        using var load = new TerminalFirstLoad(Steps(), () => true, () => tick, () => budget);
        load.Advance(() => true);
        Assert.That(load.Progress.Completed, Is.EqualTo(1));

        budget = 3;
        load.Advance(() => true);
        Assert.That(load.Progress.Completed, Is.EqualTo(4));
        Assert.That(load.LongestBudget, Is.EqualTo(3));

        IEnumerable<TerminalLoadProgress> Steps()
        {
            for (var i = 1; i <= 6; i++)
            {
                tick++;
                yield return new TerminalLoadProgress(TerminalLoadStage.Cells, i, 6);
            }
        }
    }

    [TestCase(0.004, 2)]
    [TestCase(1 / 60d, 4.1667)]
    [TestCase(1 / 14d, 12)]
    [TestCase(0.5, 12)]
    public void BudgetFor_TakesAQuarterOfTheLastFrameWithinItsBounds(double frameSeconds, double milliseconds)
    {
        const long frequency = 10_000_000;
        Assert.That(TerminalFirstLoad.BudgetFor(frameSeconds, frequency) * 1000d / frequency,
            Is.EqualTo(milliseconds).Within(0.001));
    }

    [TestCase(TerminalLayoutOutcome.Succeeded, 4)]
    [TestCase(TerminalLayoutOutcome.TimeoutFallback, 0)]
    [TestCase(TerminalLayoutOutcome.CancelledFallback, 2)]
    [TestCase(TerminalLayoutOutcome.FailedFallback, 2)]
    public void Advance_WaitingForLayout_SeparatesOutcomeAndElapsedTimeFromWorkTicks(TerminalLayoutOutcome outcome, long workerTicks)
    {
        long tick = 17;
        var ready = false;
        var polls = 0;
        TerminalFirstLoad? current = null;
        using var load = new TerminalFirstLoad(Steps(), () => true, () => tick, () => 10);
        current = load;
        load.Advance(() => true);
        Assert.That(polls, Is.EqualTo(1));
        Assert.That(load.Progress.Stage, Is.EqualTo(TerminalLoadStage.Layout));
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Pending));
        Assert.That(load.LayoutOutcome, Is.EqualTo(TerminalLayoutOutcome.Pending));

        tick += 1000;
        load.Advance(() => true);
        Assert.That(polls, Is.EqualTo(2));
        ready = true;
        load.Advance(() => true);
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Complete));
        Assert.That(load.LayoutOutcome, Is.EqualTo(outcome));
        Assert.That(load.LayoutElapsedTicks, Is.EqualTo(1002));
        Assert.That(load.LayoutWorkerTicks, Is.EqualTo(workerTicks));
        Assert.That(load.TicksFor(TerminalLoadStage.Layout), Is.EqualTo(5));
        Assert.That(load.LongestSlice, Is.EqualTo(3));

        IEnumerable<TerminalLoadProgress> Steps()
        {
            current!.BeginLayoutSubmission(tick);
            while (!ready)
            {
                polls++;
                tick++;
                yield return new TerminalLoadProgress(TerminalLoadStage.Layout, yieldFrame: true);
            }
            current.FinishLayout(outcome, tick, workerTicks);
            tick += 3;
            yield return new TerminalLoadProgress(TerminalLoadStage.Layout);
        }
    }

    [TestCase(TerminalLayoutOutcome.SyncOnly, 0)]
    [TestCase(TerminalLayoutOutcome.RejectedOrBusy, 0)]
    [TestCase(TerminalLayoutOutcome.Succeeded, 2)]
    public void Advance_WithoutLayoutWait_ObsolescenceStillConsumesOrdinaryAttempt(TerminalLayoutOutcome outcome, long elapsed)
    {
        long tick = 17;
        TerminalFirstLoad? current = null;
        using var load = new TerminalFirstLoad(Steps(), () => false, () => tick, () => 10);
        current = load;
        load.Advance(() => true);
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Obsolete));
        Assert.That(load.LayoutOutcome, Is.EqualTo(outcome));
        Assert.That(load.LayoutElapsedTicks, Is.EqualTo(elapsed));
        Assert.That(load.NextAttempt.Number, Is.EqualTo(2));
        Assert.That(load.NextAttempt.AllowsBackgroundLayout, Is.False);

        IEnumerable<TerminalLoadProgress> Steps()
        {
            if (outcome == TerminalLayoutOutcome.RejectedOrBusy) current!.RejectLayoutSubmission();
            else if (outcome == TerminalLayoutOutcome.Succeeded)
            {
                current!.BeginLayoutSubmission(tick);
                tick += 2;
                current.FinishLayout(outcome, tick, workerTicks: 1);
            }
            yield return new TerminalLoadProgress(TerminalLoadStage.Layout);
        }
    }

    [TestCase(TerminalLoadStage.Keys)]
    [TestCase(TerminalLoadStage.Layout)]
    public void Advance_ObsoleteAfterWaitingForGrouping_RereadsAtTheSameAttemptWithoutBackgroundWork(TerminalLoadStage stage)
    {
        using var load = new TerminalFirstLoad(Steps(), () => false, () => 0, () => 1);
        load.Advance(() => true);
        load.Advance(() => true);

        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Obsolete));
        Assert.That(load.LayoutOutcome, Is.EqualTo(TerminalLayoutOutcome.SyncOnly));
        Assert.That(load.NextAttempt.Number, Is.EqualTo(1));
        Assert.That(load.NextAttempt.AllowsBackgroundLayout, Is.False);

        IEnumerable<TerminalLoadProgress> Steps()
        {
            yield return new TerminalLoadProgress(stage, yieldFrame: true);
        }
    }

    [TestCase(false, TerminalLayoutOutcome.Obsolete)]
    [TestCase(true, TerminalLayoutOutcome.Cancelled)]
    public void Advance_AbandoningPendingLayout_RecordsElapsedTime(bool cancelled, TerminalLayoutOutcome expected)
    {
        long tick = 17;
        TerminalFirstLoad? current = null;
        using var load = new TerminalFirstLoad(Steps(), () => false, () => tick, () => 10);
        current = load;
        load.Advance(() => true);
        tick += 1000;
        load.Advance(() => !cancelled);
        Assert.That(load.State, Is.EqualTo(cancelled ? TerminalLoadState.Cancelled : TerminalLoadState.Obsolete));
        Assert.That(load.LayoutOutcome, Is.EqualTo(expected));
        Assert.That(load.LayoutElapsedTicks, Is.EqualTo(1000));
        Assert.That(load.LayoutWorkerTicks, Is.Zero);
        Assert.That(load.LongestSlice, Is.Zero);

        IEnumerable<TerminalLoadProgress> Steps()
        {
            current!.BeginLayoutSubmission(tick);
            yield return new TerminalLoadProgress(TerminalLoadStage.Layout, yieldFrame: true);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Advance_WindowCancelled_DisposesWorkWithoutCommit(bool duringStep)
    {
        long tick = 0;
        var released = false;
        Action? cancel = null;
        using var load = new TerminalFirstLoad(Steps(), () => throw new AssertionException("Unexpected commit."), () => tick, () => 1);
        cancel = load.Dispose;
        load.Advance(() => true);
        if (!duringStep) load.Advance(() => false);
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Cancelled));
        Assert.That(released, Is.True);

        IEnumerable<TerminalLoadProgress> Steps()
        {
            try
            {
                tick++;
                if (duringStep) cancel!();
                yield return default;
            }
            finally { released = true; }
        }
    }

    [TestCase(true, TerminalLoadState.Complete, 2)]
    [TestCase(false, TerminalLoadState.Failed, TerminalFirstLoad.MaximumAttempts)]
    public void Advance_ObsoleteAttempts_CompleteOnRetryOrFailAtTheLimit(bool succeeds, TerminalLoadState expected, int attempts)
    {
        var state = TerminalLoadState.Obsolete;
        var commits = 0;
        var attempt = TerminalFirstLoad.Attempt.First;
        for (var i = 1; i <= TerminalFirstLoad.MaximumAttempts && state == TerminalLoadState.Obsolete; i++)
        {
            Assert.That(attempt.Number, Is.EqualTo(i));
            using var load = new TerminalFirstLoad(Array.Empty<TerminalLoadProgress>(),
                () => ++commits == 2 && succeeds, () => 0, () => 1, attempt);
            load.Advance(() => true);
            state = load.State;
            attempt = load.NextAttempt;
            if (i == 1) Assert.That(state, Is.EqualTo(TerminalLoadState.Obsolete));
        }

        Assert.That(state, Is.EqualTo(expected));
        Assert.That(commits, Is.EqualTo(attempts));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Advance_ObsoleteAfterLayoutWait_RereadsWithAllThreeOrdinaryAttempts(bool succeeds)
    {
        var numbers = new List<int>();
        var submissions = 0;
        var commits = 0;
        var state = TerminalLoadState.Obsolete;
        var attempt = TerminalFirstLoad.Attempt.First;
        for (var read = 0; read <= TerminalFirstLoad.MaximumAttempts && state == TerminalLoadState.Obsolete; read++)
        {
            numbers.Add(attempt.Number);
            TerminalFirstLoad? current = null;
            using var load = new TerminalFirstLoad(Steps(), () => ++commits == 2 && succeeds, () => 0, () => 1, attempt);
            current = load;
            load.Advance(() => true);
            if (read == 0)
            {
                Assert.That(load.State, Is.EqualTo(TerminalLoadState.Pending));
                Assert.That(commits, Is.Zero);
                load.Advance(() => true);
                Assert.That(load.State, Is.EqualTo(TerminalLoadState.Obsolete));
            }
            state = load.State;
            attempt = load.NextAttempt;

            IEnumerable<TerminalLoadProgress> Steps()
            {
                if (!attempt.AllowsBackgroundLayout) yield break;
                submissions++;
                current!.BeginLayoutSubmission(0);
                yield return new TerminalLoadProgress(TerminalLoadStage.Layout, yieldFrame: true);
                current.FinishLayout(TerminalLayoutOutcome.Succeeded, 0);
            }
        }

        Assert.That(state, Is.EqualTo(succeeds ? TerminalLoadState.Complete : TerminalLoadState.Failed));
        Assert.That(numbers, Is.EqualTo(succeeds ? new[] { 1, 1 } : new[] { 1, 1, 2, 3 }));
        Assert.That(commits, Is.EqualTo(numbers.Count));
        Assert.That(submissions, Is.EqualTo(1));
    }

    [Test]
    public void Advance_CommitThrowsAfterLayoutWait_DoesNotGetAnotherRead()
    {
        var error = new InvalidOperationException("Fault injected.");
        TerminalFirstLoad? current = null;
        using var load = new TerminalFirstLoad(Steps(), () => throw error, () => 0, () => 1);
        current = load;
        load.Advance(() => true);
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Pending));
        load.Advance(() => true);
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Failed));
        Assert.That(load.Error, Is.SameAs(error));

        IEnumerable<TerminalLoadProgress> Steps()
        {
            current!.BeginLayoutSubmission(0);
            yield return new TerminalLoadProgress(TerminalLoadStage.Layout, yieldFrame: true);
            current.FinishLayout(TerminalLayoutOutcome.Succeeded, 0);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Advance_ReadOrCommitThrows_ReportsFailureWithoutCompleting(bool atCommit)
    {
        var error = new InvalidOperationException("Fault injected.");
        using var load = new TerminalFirstLoad(Steps(), () => throw error, () => 0, () => 1);
        load.Advance(() => true);
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Failed));
        Assert.That(load.Error, Is.SameAs(error));

        IEnumerable<TerminalLoadProgress> Steps()
        {
            if (!atCommit) throw error;
            yield return default;
        }
    }
}
