using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Background;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Background;

[TestFixture]
internal sealed class BackgroundBatchTests
{
    [TestCase(1000, 64, 16, 4)]
    [TestCase(1000, 64, 4, 2)]
    [TestCase(1000, 64, 1, 1)]
    [TestCase(130, 64, 16, 2)]
    [TestCase(10, 64, 16, 1)]
    public void ChunksFor_KeepsHalfTheCoresAndAMinimumPerChunk(int items, int minimum, int processors, int expected) =>
        Assert.That(BackgroundBatch.ChunksFor(items, minimum, processors), Is.EqualTo(expected));

    [TestCase(10, 3)]
    [TestCase(7, 4)]
    [TestCase(2, 4)]
    public void Range_CoversEveryItemOnceInOrder(int count, int chunks)
    {
        var covered = Enumerable.Range(0, chunks).SelectMany(chunk =>
        {
            var (start, end) = BackgroundBatch.Range(chunk, chunks, count);
            return Enumerable.Range(start, end - start);
        });

        Assert.That(covered, Is.EqualTo(Enumerable.Range(0, count)));
    }

    [Test]
    public void TryFinish_EveryChunkDone_ReportsEachChunk()
    {
        var lane = new BackgroundLane();
        var queue = new List<Action<CancellationToken>>();
        var ran = new int[3];
        using var batch = Start(lane, 3, (chunk, check) => { check(); ran[chunk]++; }, queue)!;

        Assert.That(batch.TryFinish(0), Is.False);
        queue[2](default);
        queue[0](default);
        Assert.That(batch.TryFinish(0), Is.False, "A queued chunk is still on its way.");
        queue[1](default);

        Assert.That(batch.TryFinish(0), Is.True);
        Assert.That(ran, Is.EqualTo(new[] { 1, 1, 1 }));
        Assert.That(batch.DoneChunks, Is.EqualTo(3));
        Assert.That(Enumerable.Range(0, 3).All(batch.IsDone), Is.True);
        Assert.That(batch.AnyFailed || batch.IsModCancelled, Is.False);
        Assert.That(Start(lane, 1, (_, _) => { }, new List<Action<CancellationToken>>()), Is.Not.Null,
            "A finished batch leaves its lane.");
    }

    [Test]
    public void TryFinish_ChunksRunningOnThePool_WaitsForThemAll()
    {
        var lane = new BackgroundLane();
        var results = new int[400];
        using var batch = BackgroundBatch.TryStart(lane, 4, (chunk, check) =>
        {
            var (start, end) = BackgroundBatch.Range(chunk, 4, results.Length);
            for (var index = start; index < end; index++)
            {
                check();
                results[index] = index * 2;
            }
        }, Stopwatch.GetTimestamp(), Stopwatch.Frequency, "test", (_, work) => ThreadPool.QueueUserWorkItem(_ => work(default)))!;

        var deadline = Stopwatch.GetTimestamp() + 10 * Stopwatch.Frequency;
        while (!batch.TryFinish(Stopwatch.GetTimestamp()) && Stopwatch.GetTimestamp() < deadline) Thread.Sleep(1);

        Assert.That(batch.DoneChunks, Is.EqualTo(4));
        Assert.That(results, Is.EqualTo(Enumerable.Range(0, results.Length).Select(index => index * 2)));
    }

    [Test]
    public void TryFinish_QueuedChunkNeverStarted_GivesUpAfterTheStallAndKeepsTheLaneUntilItExits()
    {
        var lane = new BackgroundLane();
        var queue = new List<Action<CancellationToken>>();
        var ran = 0;
        using var batch = Start(lane, 2, (_, _) => ran++, queue)!;
        queue[0](default);

        // A finished chunk is progress: the stall counts from its end.
        var finished = Stopwatch.GetTimestamp();
        Assert.That(batch.TryFinish(finished), Is.False);
        Assert.That(batch.TryFinish(finished + Stopwatch.Frequency), Is.True);
        Assert.That(batch.IsDone(0) && !batch.IsDone(1), Is.True, "Finished chunks stay usable.");
        Assert.That(Start(lane, 1, (_, _) => { }, new List<Action<CancellationToken>>()), Is.Null);

        queue[1](default);
        Assert.That(ran, Is.EqualTo(1), "A chunk started after the batch was given up does nothing.");
        Assert.That(Start(lane, 1, (_, _) => { }, new List<Action<CancellationToken>>()), Is.Not.Null);
    }

    [Test]
    public void TryFinish_RunningChunk_IsWaitedForPastTheStall()
    {
        var lane = new BackgroundLane();
        var queue = new List<Action<CancellationToken>>();
        BackgroundBatch? batch = null;
        bool? finishedWhileRunning = null;
        batch = Start(lane, 1, (_, _) => finishedWhileRunning = batch!.TryFinish(long.MaxValue), queue)!;
        using (batch)
        {
            queue[0](default);

            Assert.That(finishedWhileRunning, Is.False);
            Assert.That(batch.TryFinish(long.MaxValue), Is.True);
            Assert.That(batch.IsDone(0), Is.True);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryStart_FirstChunkRefused_LeavesNoBatch(bool throws)
    {
        var lane = new BackgroundLane();
        Assert.That(BackgroundBatch.TryStart(lane, 2, (_, _) => { }, 0, Stopwatch.Frequency, "test",
            (_, _) => throws ? throw new InvalidOperationException("Queue unavailable.") : false), Is.Null);
        Assert.That(Start(lane, 1, (_, _) => { }, new List<Action<CancellationToken>>()), Is.Not.Null);
    }

    [Test]
    public void TryStart_LaterChunkRefused_CountsAsFailed()
    {
        var lane = new BackgroundLane();
        Action<CancellationToken>? first = null;
        var submissions = 0;
        using var batch = BackgroundBatch.TryStart(lane, 2, (_, _) => { }, 0, Stopwatch.Frequency, "test",
            (_, work) => { if (submissions++ > 0) return false; first = work; return true; })!;
        first!(default);

        Assert.That(batch.TryFinish(0), Is.True);
        Assert.That(batch.DoneChunks, Is.EqualTo(1));
        Assert.That(batch.AnyFailed, Is.True);
    }

    [Test]
    public void Run_FailedOrModCancelledChunk_IsReportedAndNotDone()
    {
        var queue = new List<Action<CancellationToken>>();
        using var batch = Start(new BackgroundLane(), 2, (chunk, check) =>
        {
            if (chunk == 0) throw new InvalidOperationException("Broken.");
            check();
        }, queue)!;
        using var stopped = new CancellationTokenSource();
        queue[0](default);
        stopped.Cancel();
        queue[1](stopped.Token);

        Assert.That(batch.TryFinish(0), Is.True);
        Assert.That(batch.AnyFailed, Is.True);
        Assert.That(batch.IsModCancelled, Is.True);
        Assert.That(batch.DoneChunks, Is.Zero);
    }

    [Test]
    public void Dispose_StopsARunningChunkAtItsNextCheck()
    {
        var queue = new List<Action<CancellationToken>>();
        var steps = 0;
        BackgroundBatch? batch = null;
        batch = Start(new BackgroundLane(), 1, (_, check) =>
        {
            for (var step = 0; step < 10; step++)
            {
                check();
                if (++steps == 3) batch!.Dispose();
            }
        }, queue)!;

        queue[0](default);

        Assert.That(steps, Is.EqualTo(3));
        Assert.That(batch.IsDone(0), Is.False);
        Assert.That(batch.TryFinish(0), Is.True);
    }

    private static BackgroundBatch? Start(BackgroundLane lane, int chunks, Action<int, Action> work,
        List<Action<CancellationToken>> queue) =>
        BackgroundBatch.TryStart(lane, chunks, work, 0, Stopwatch.Frequency, "test", (_, run) =>
        {
            queue.Add(run);
            return true;
        });
}
