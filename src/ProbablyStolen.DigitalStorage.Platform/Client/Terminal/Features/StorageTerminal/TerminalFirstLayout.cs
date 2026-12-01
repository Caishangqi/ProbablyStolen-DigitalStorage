using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

internal sealed class TerminalFirstLayout : IDisposable
{
    internal const int MinimumEntries = 128;

    private static readonly Result Discarded = new(null, default, 0);
    private static object? _inFlight;
    private readonly object _admission;
    private readonly TerminalInventorySnapshot _snapshot;
    private readonly TerminalSortOrder _order;
    private readonly TerminalSortDirection _direction;
    private readonly long _queuedAt;
    private Result? _completion;

    private TerminalFirstLayout(object admission, IReadOnlyList<TerminalEntry> entries, bool storageUnavailable,
        TerminalSortOrder order, TerminalSortDirection direction, long queuedAt)
    {
        _admission = admission;
        _snapshot = new TerminalInventorySnapshot(true, entries, storageUnavailable);
        _order = order;
        _direction = direction;
        _queuedAt = queuedAt;
    }

    internal static TerminalFirstLayout? TryStart(IReadOnlyList<TerminalEntry> entries, bool storageUnavailable,
        TerminalSortOrder order, TerminalSortDirection direction, long queuedAt, string modId,
        Func<string, Action<CancellationToken>, bool> schedule)
    {
        // Keep one native submission in flight even if a window closes while its job is still queued.
        var admission = new object();
        if (Interlocked.CompareExchange(ref _inFlight, admission, null) != null) return null;
        TerminalFirstLayout? job = null;
        var accepted = false;
        try
        {
            job = new TerminalFirstLayout(admission, entries, storageUnavailable, order, direction, queuedAt);
            try { accepted = schedule(modId, job.Run); }
            catch (Exception error) when (IsRecoverable(error)) { }
            return accepted ? job : null;
        }
        finally
        {
            if (!accepted)
            {
                job?.Dispose();
                Release(admission);
            }
        }
    }

    internal bool TryFinish(long now, out Result? result)
    {
        result = null;
        // The loader may cancel a queued job without ever invoking its delegate.
        if (Volatile.Read(ref _completion) == null && now - _queuedAt < Stopwatch.Frequency) return false;
        var completion = Interlocked.Exchange(ref _completion, Discarded);
        if (!ReferenceEquals(completion, Discarded)) result = completion;
        return true;
    }

    public void Dispose() => Interlocked.Exchange(ref _completion, Discarded);

    private void Run(CancellationToken modToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            StorageMenu? menu = null;
            try { menu = StorageMenu.BuildIdentitySnapshot(_snapshot, _order, _direction, CheckCancellation); }
            catch (Exception error) when (IsRecoverable(error)) { }
            Interlocked.CompareExchange(ref _completion, new Result(menu, modToken, Stopwatch.GetTimestamp() - started), null);
        }
        finally { Release(_admission); }

        void CheckCancellation()
        {
            modToken.ThrowIfCancellationRequested();
            if (ReferenceEquals(Volatile.Read(ref _completion), Discarded)) throw new OperationCanceledException();
        }
    }

    private static void Release(object admission) => Interlocked.CompareExchange(ref _inFlight, null, admission);

    private static bool IsRecoverable(Exception error) => error is not OutOfMemoryException &&
        error is not StackOverflowException && error is not AccessViolationException;

    internal sealed class Result
    {
        private readonly StorageMenu? _menu;
        private readonly CancellationToken _modToken;

        internal Result(StorageMenu? menu, CancellationToken modToken, long workerTicks)
        {
            _menu = menu;
            _modToken = modToken;
            WorkerTicks = workerTicks;
        }

        internal bool IsCancelled => _modToken.IsCancellationRequested;
        internal StorageMenu? Menu => IsCancelled ? null : _menu;
        internal long WorkerTicks { get; }
    }
}
