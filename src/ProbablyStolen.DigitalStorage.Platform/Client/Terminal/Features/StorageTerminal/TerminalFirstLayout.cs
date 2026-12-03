using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Background;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

/// <summary>
/// Builds a first view off the main thread: grouped each entry alone, or by a projection detached from the window and
/// the game (<see cref="StoragePresentationPipeline.Detach"/>).
/// </summary>
internal sealed class TerminalFirstLayout : IDisposable
{
    internal const int MinimumEntries = 128;

    private static readonly BackgroundLane Lane = new();
    private readonly TerminalInventorySnapshot _snapshot;
    private readonly TerminalSortOrder _order;
    private readonly TerminalSortDirection _direction;
    private readonly Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? _project;
    private BackgroundBatch? _batch;
    private StorageMenu? _menu;
    private bool _finished;

    private TerminalFirstLayout(IReadOnlyList<TerminalEntry> entries, bool storageUnavailable, TerminalSortOrder order,
        TerminalSortDirection direction, Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? project)
    {
        _project = project;
        _snapshot = new TerminalInventorySnapshot(true, entries, storageUnavailable);
        _order = order;
        _direction = direction;
    }

    internal static TerminalFirstLayout? TryStart(IReadOnlyList<TerminalEntry> entries, bool storageUnavailable,
        TerminalSortOrder order, TerminalSortDirection direction,
        Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? project, long queuedAt, string modId,
        Func<string, Action<CancellationToken>, bool> schedule)
    {
        var job = new TerminalFirstLayout(entries, storageUnavailable, order, direction, project);
        job._batch = BackgroundBatch.TryStart(Lane, 1, job.Run, queuedAt, Stopwatch.Frequency, modId, schedule);
        return job._batch == null ? null : job;
    }

    /// <summary>
    /// Gets whether waiting is over. The result is null when the job was given up or never started, and is handed out
    /// once; its menu is null when the build failed or the mod stopped.
    /// </summary>
    internal bool TryFinish(long now, out Result? result)
    {
        result = null;
        if (_finished) return true;
        if (!_batch!.TryFinish(now)) return false;
        _finished = true;
        if (_batch.IsDone(0) || _batch.IsModCancelled || _batch.AnyFailed)
            result = new Result(_batch.IsDone(0) ? Volatile.Read(ref _menu) : null, _batch, _batch.LongestWorkerTicks);
        return true;
    }

    public void Dispose()
    {
        _finished = true;
        _batch?.Dispose();
    }

    private void Run(int chunk, Action checkCancellation) =>
        Volatile.Write(ref _menu, StorageMenu.BuildSnapshot(_snapshot, _order, _direction, _project, checkCancellation));

    internal sealed class Result
    {
        private readonly StorageMenu? _menu;
        private readonly BackgroundBatch _batch;

        internal Result(StorageMenu? menu, BackgroundBatch batch, long workerTicks)
        {
            _menu = menu;
            _batch = batch;
            WorkerTicks = workerTicks;
        }

        internal bool IsCancelled => _batch.IsModCancelled;
        internal StorageMenu? Menu => IsCancelled ? null : _menu;
        internal long WorkerTicks { get; }
    }
}
