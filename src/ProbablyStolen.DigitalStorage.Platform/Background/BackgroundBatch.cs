using System;
using System.Diagnostics;
using System.Threading;

namespace ProbablyStolen.DigitalStorage.Platform.Background;

/// <summary>
/// Admits one batch of a kind of background work at a time in this process. A batch leaves only when every chunk the
/// loader accepted has exited, so work the loader never runs keeps its kind on the main thread instead of piling up.
/// </summary>
internal sealed class BackgroundLane
{
    private object? _inFlight;

    internal bool TryEnter(object batch) => Interlocked.CompareExchange(ref _inFlight, batch, null) == null;

    internal void Leave(object batch) => Interlocked.CompareExchange(ref _inFlight, null, batch);
}

/// <summary>
/// Pure work split into chunks, each submitted once to the game's background runner, which runs it on the thread pool
/// under this mod's cancellation token. The main thread polls the batch once a frame; nothing is called back.
/// <para>
/// A chunk owns the part of the results it writes and touches nothing the main thread changes. The loader may cancel
/// a queued chunk without ever invoking it, and the pool may be slow to start one, so the batch gives up when chunks
/// are still waiting and none started or finished for <see cref="StallSeconds"/>; the caller then does the missing
/// part on the main thread. A chunk that started runs to its end or to the next cancellation check.
/// </para>
/// </summary>
internal sealed class BackgroundBatch : IDisposable
{
    internal const int MaximumChunks = 4;
    internal const double StallSeconds = 1;

    private const int Queued = 0;
    private const int Running = 1;
    private const int Done = 2;
    private const int Cancelled = 3;
    private const int Failed = 4;

    private readonly BackgroundLane _lane;
    private readonly Action<int, Action> _work;
    private readonly long _stallTicks;
    private readonly int[] _states;
    private readonly long[] _workerTicks;
    private long _lastProgress;
    // Chunks accepted by the loader that have not exited, plus one held while chunks are being submitted.
    private int _open = 1;
    private int _discarded;
    private int _ran;
    private CancellationToken _modToken;

    private BackgroundBatch(BackgroundLane lane, int chunks, Action<int, Action> work, long submittedAt, long frequency)
    {
        _lane = lane;
        _work = work;
        _stallTicks = (long)(StallSeconds * frequency);
        _states = new int[chunks];
        _workerTicks = new long[chunks];
        _lastProgress = submittedAt;
    }

    /// <summary>Gets the number of chunks for a count of items, keeping at least a minimum of items in each.</summary>
    internal static int ChunksFor(int items, int minimumPerChunk, int processors)
    {
        // Half the cores stay with the game's main and render threads and its own pool work.
        var cores = Math.Max(1, Math.Min(MaximumChunks, processors / 2));
        return Math.Max(1, Math.Min(cores, items / Math.Max(1, minimumPerChunk)));
    }

    /// <summary>Gets the items of one chunk, an even share of the count in order.</summary>
    internal static (int Start, int End) Range(int chunk, int chunks, int count) =>
        ((int)((long)count * chunk / chunks), (int)((long)count * (chunk + 1) / chunks));

    /// <summary>
    /// Submits the chunks, or returns null when the lane is busy or the first chunk is refused. A later chunk the
    /// loader refuses counts as failed. <paramref name="work"/> gets the chunk and a check that throws
    /// <see cref="OperationCanceledException"/> once the mod stops or the batch is given up.
    /// </summary>
    internal static BackgroundBatch? TryStart(BackgroundLane lane, int chunks, Action<int, Action> work, long submittedAt,
        long frequency, string modId, Func<string, Action<CancellationToken>, bool> schedule)
    {
        if (chunks < 1) throw new ArgumentOutOfRangeException(nameof(chunks));
        var batch = new BackgroundBatch(lane, chunks, work, submittedAt, frequency);
        if (!lane.TryEnter(batch)) return null;
        for (var chunk = 0; chunk < chunks; chunk++)
        {
            var index = chunk;
            Interlocked.Increment(ref batch._open);
            var accepted = false;
            try { accepted = schedule(modId, token => batch.Run(index, token)); }
            catch (Exception error) when (IsRecoverable(error)) { }
            if (accepted) continue;
            batch.Exit();
            Volatile.Write(ref batch._states[index], Failed);
            if (index > 0) continue;
            batch.Dispose();
            batch.Exit();
            return null;
        }

        batch.Exit();
        return batch;
    }

    internal int Chunks => _states.Length;

    internal int DoneChunks => Count(Done);

    internal bool AnyFailed => Count(Failed) > 0;

    /// <summary>Gets whether the mod was stopped; its results are not used then.</summary>
    internal bool IsModCancelled => Volatile.Read(ref _ran) != 0 && _modToken.IsCancellationRequested;

    internal long LongestWorkerTicks
    {
        get
        {
            long longest = 0;
            for (var chunk = 0; chunk < _workerTicks.Length; chunk++)
                longest = Math.Max(longest, Interlocked.Read(ref _workerTicks[chunk]));
            return longest;
        }
    }

    internal long TotalWorkerTicks
    {
        get
        {
            long total = 0;
            for (var chunk = 0; chunk < _workerTicks.Length; chunk++) total += Interlocked.Read(ref _workerTicks[chunk]);
            return total;
        }
    }

    internal bool IsDone(int chunk) => Volatile.Read(ref _states[chunk]) == Done;

    /// <summary>
    /// Gets whether waiting is over: every chunk exited, the batch was given up, or chunks are still queued and
    /// nothing started or finished for the stall time. Once over, chunks still running stop at their next check.
    /// </summary>
    internal bool TryFinish(long now)
    {
        if (Volatile.Read(ref _discarded) == 0)
        {
            var queued = false;
            for (var chunk = 0; chunk < _states.Length; chunk++)
            {
                var state = Volatile.Read(ref _states[chunk]);
                if (state == Running) return false;
                queued |= state == Queued;
            }
            if (queued && now - Interlocked.Read(ref _lastProgress) < _stallTicks) return false;
        }

        Dispose();
        return true;
    }

    /// <summary>Gives the batch up; chunks not yet started do nothing and running ones stop at their next check.</summary>
    public void Dispose() => Interlocked.Exchange(ref _discarded, 1);

    private void Run(int chunk, CancellationToken modToken)
    {
        try
        {
            // Every chunk gets the same token of this mod.
            _modToken = modToken;
            Volatile.Write(ref _ran, 1);
            if (Volatile.Read(ref _discarded) != 0 || modToken.IsCancellationRequested)
            {
                Volatile.Write(ref _states[chunk], Cancelled);
                return;
            }
            Volatile.Write(ref _states[chunk], Running);
            var started = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _lastProgress, started);
            var state = Done;
            try { _work(chunk, Check); }
            catch (OperationCanceledException) { state = Cancelled; }
            catch (Exception error) when (IsRecoverable(error)) { state = Failed; }
            var ended = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _workerTicks[chunk], ended - started);
            Interlocked.Exchange(ref _lastProgress, ended);
            Volatile.Write(ref _states[chunk], state);
        }
        finally { Exit(); }

        void Check()
        {
            modToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _discarded) != 0) throw new OperationCanceledException();
        }
    }

    private void Exit()
    {
        if (Interlocked.Decrement(ref _open) == 0) _lane.Leave(this);
    }

    private int Count(int state)
    {
        var count = 0;
        for (var chunk = 0; chunk < _states.Length; chunk++)
            if (Volatile.Read(ref _states[chunk]) == state) count++;
        return count;
    }

    private static bool IsRecoverable(Exception error) => error is not OutOfMemoryException &&
        error is not StackOverflowException && error is not AccessViolationException;
}
