using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Refreshes single-cell tooltip summaries after inventory changes finish on the main thread.</summary>
internal sealed class CellLoreCache : IDisposable
{
    private static readonly CellStatusSnapshot Pending = new();
    private static readonly CellStatusSnapshot Unavailable = new() { Status = CellStatusSnapshot.ReadStatus.Unavailable };
    private readonly StorageEventBus _bus;
    private IDisposable[] _subscriptions = Array.Empty<IDisposable>();
    private static readonly long FrameBudget = Math.Max(1, Stopwatch.Frequency / 500);
    private readonly Func<IEnumerator, bool> _start;
    private readonly Func<int> _frame;
    private readonly Action<Exception> _report;
    private readonly Queue<(GameItem Cell, int EnqueuedFrame)> _queue = new();
    private readonly HashSet<GameItem> _pendingCells = new();
    private ConditionalWeakTable<GameItem, Entry> _summaries = new();
    private bool _enabled;
    private bool _running;
    private int _run;

    internal CellLoreCache(StorageEventBus bus, Func<IEnumerator, bool> start, Func<int> frame, Action<Exception> report) =>
        (_bus, _start, _frame, _report) = (bus, start, frame, report);

    internal void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        _subscriptions = new[]
        {
            _bus.Subscribe<CellContentsChanged>(change => Enqueue(change.Cell)),
            _bus.Subscribe<CellPartitionCommitted>(change => Enqueue(change.Cell)),
            _bus.Subscribe<CellModulesChanged>(change => Enqueue(change.Cell))
        };
    }

    internal IReadOnlyList<LoreLine> Read(GameItem cell)
    {
        var snapshot = ReadStatus(cell);
        if (ReferenceEquals(snapshot, Pending))
        {
            // An item inventory owned by an active transfer already published a verified value. Keep it until the
            // deferred refresh, but do not reuse it when the projection was invalidated or the cell health changed.
            if (_summaries.TryGetValue(cell, out var previous) && previous.Snapshot.Status == CellStatusSnapshot.ReadStatus.Ready &&
                BasicCellHandler.Instance.IsLoaded(cell) && previous.Snapshot.Health.Equals(CellHealth.Get(cell)))
                return previous.Lines;
            return new[] { new LoreLine("cell_storage_pending") };
        }
        if (ReferenceEquals(snapshot, Unavailable)) return new[] { new LoreLine("cell_storage_unavailable") };
        return _summaries.TryGetValue(cell, out var current) ? current.Lines : CellLore.Lines(snapshot);
    }

    internal CellStatusSnapshot ReadStatus(GameItem cell)
    {
        if (_summaries.TryGetValue(cell, out var entry) && entry.Version == BasicCellHandler.Instance.Version(cell))
            return entry.Snapshot;
        Enqueue(cell);
        return Pending;
    }

    internal void Invalidate(GameItem cell)
    {
        BasicCellHandler.Instance.NoteChange(cell);
        _summaries.Remove(cell);
        Enqueue(cell);
    }

    internal void Enqueue(GameItem cell)
    {
        if (!_enabled) return;
        if (CellFamily.OfCell(cell.identifier) == null)
        {
            _summaries.Remove(cell);
            return;
        }
        // Repeated changes must not postpone a refresh while a machine moves items every frame.
        if (_pendingCells.Add(cell)) _queue.Enqueue((cell, _frame()));
        if (_running) return;
        _running = true;
        try { _running = _start(Drain(_run)); }
        catch (Exception error)
        {
            _running = false;
            _report(error);
        }
    }

    internal void Reset()
    {
        _run++;
        _running = false;
        _queue.Clear();
        _pendingCells.Clear();
        _summaries = new();
    }

    public void Dispose()
    {
        if (!_enabled) return;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions = Array.Empty<IDisposable>();
        _enabled = false;
        Reset();
    }

    private IEnumerator Drain(int run)
    {
        try
        {
            // Native page callbacks see the move before its caller commits the new usage.
            yield return null;
            var start = Stopwatch.GetTimestamp();
            while (run == _run && _queue.TryPeek(out var next))
            {
                if (SaveManager.IsDecoding || next.EnqueuedFrame == _frame())
                {
                    yield return null;
                    start = Stopwatch.GetTimestamp();
                    continue;
                }
                var cell = _queue.Dequeue().Cell;
                _pendingCells.Remove(cell);
                var version = BasicCellHandler.Instance.Version(cell);
                using var steps = Refresh(cell, version, run).GetEnumerator();
                while (CanDrain(run) && Advance(cell, version, run, steps))
                {
                    if (Stopwatch.GetTimestamp() - start < FrameBudget) continue;
                    yield return null;
                    start = Stopwatch.GetTimestamp();
                }
                if (Stopwatch.GetTimestamp() - start >= FrameBudget && _queue.Count != 0)
                {
                    yield return null;
                    start = Stopwatch.GetTimestamp();
                }
            }
        }
        finally
        {
            if (run == _run) _running = false;
        }
    }

    private bool CanDrain(int run) => run == _run && !SaveManager.IsDecoding;

    private bool Advance(GameItem cell, long version, int run, IEnumerator<int> steps)
    {
        try { return steps.MoveNext(); }
        catch (Exception error)
        {
            Publish(cell, version, run, Unavailable);
            _report(error);
            return false;
        }
    }

    private IEnumerable<int> Refresh(GameItem cell, long version, int run)
    {
        if (CellFamily.OfCell(cell.identifier) is not { } family || family.TierOfCell(cell.identifier) is not { } tier ||
            cell.unitCount <= 0 || cell is GameItemElement element && element.IsDestroyed()) yield break;
        if (!BasicCellHandler.IsAssembled(cell, family) || CellPages.Tabs(cell) is not { } tabs)
        {
            Publish(cell, version, run, Unavailable);
            yield break;
        }

        if (family == CellFamily.Fluids)
        {
            var snapshot = CellUpgradeInventory.ReadStatus(cell, family, tier, CellUpgradeInventory.Read(cell), LoadView, _report);
            Publish(cell, version, run, snapshot);
            yield break;
        }

        var input = new CellStatusSnapshot { Schema = CellTags.ReadSchema(cell), Health = CellHealth.Get(cell), Tier = tier };
        if (input.Health.IsMountable && !BasicCellHandler.Instance.IsLoaded(cell))
        {
            var complete = CellTags.TryReadLayout(cell, out var layout);
            if (complete)
            {
                foreach (var issue in CellPages.CheckLinks(cell, tabs, layout!))
                {
                    if (issue != null)
                    {
                        complete = false;
                        break;
                    }
                    yield return 0;
                    if (BasicCellHandler.Instance.Version(cell) != version) break;
                }
            }
            if (complete && BasicCellHandler.Instance.Version(cell) == version)
                foreach (var step in BasicCellHandler.Instance.LoadSteps(cell, trackRecord: false)) yield return step;
            else if (!complete && input.Health.Status == CellHealthStatus.Available)
                input.Health = new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.InvalidLayout);
        }

        if (BasicCellHandler.Instance.Version(cell) != version)
        {
            if (!_pendingCells.Contains(cell)) Enqueue(cell);
            yield break;
        }
        if (input.Health.Status == CellHealthStatus.Available && CellPages.HasExcludedRoots(cell))
            input.Health = new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RestoreFailed);
        if (input.Health.IsMountable && input.Health.Status != CellHealthStatus.Protected &&
            !CellPages.HasExcludedRoots(cell) && BasicCellHandler.Instance.TryGetContents(cell, out _, out var usage))
        {
            input.Status = CellStatusSnapshot.ReadStatus.Ready;
            input.StoredTypes = usage.TypeCount;
            input.StoredAmount = usage.AreaUnits;
            input.Partition = CellPartitionTags.Read(cell);
            input.Upgrades = CellUpgradeInventory.Read(cell);
            input.ExpansionStage = CellUpgradeInventory.Stage(cell);
        }
        else input.Status = CellStatusSnapshot.ReadStatus.Unavailable;
        Publish(cell, version, run, input);
    }

    private static CellView LoadView(GameItem cell) => BasicCellHandler.Instance.LoadView(cell, CellWriteState.ExtractOnly);

    private void Publish(GameItem cell, long version, int run, CellStatusSnapshot snapshot)
    {
        if (!CanDrain(run) || version != BasicCellHandler.Instance.Version(cell)) return;
        _summaries.Remove(cell);
        _summaries.Add(cell, new Entry(version, snapshot, CellLore.Lines(snapshot)));
    }

    private sealed class Entry
    {
        internal Entry(long version, CellStatusSnapshot snapshot, IReadOnlyList<LoreLine> lines) =>
            (Version, Snapshot, Lines) = (version, snapshot, lines);
        internal long Version { get; }
        internal CellStatusSnapshot Snapshot { get; }
        internal IReadOnlyList<LoreLine> Lines { get; }
    }
}
