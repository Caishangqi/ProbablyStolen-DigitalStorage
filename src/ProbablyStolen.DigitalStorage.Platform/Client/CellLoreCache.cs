using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Refreshes single-cell tooltip summaries after inventory changes finish on the main thread.</summary>
internal sealed class CellLoreCache : IDisposable
{
    private static readonly IReadOnlyList<LoreLine> Pending = new[] { new LoreLine("cell_storage_pending") };
    private static readonly IReadOnlyList<LoreLine> Unavailable = new[] { new LoreLine("cell_storage_unavailable") };
    private static readonly long FrameBudget = Math.Max(1, Stopwatch.Frequency / 500);
    private readonly Func<IEnumerator, bool> _start;
    private readonly Func<int> _frame;
    private readonly Action<Exception> _report;
    private readonly LinkedList<GameItem> _queue = new();
    private readonly Dictionary<GameItem, (LinkedListNode<GameItem> Node, int Frame)> _pendingCells = new();
    private ConditionalWeakTable<GameItem, IReadOnlyList<LoreLine>> _summaries = new();
    private bool _enabled;
    private bool _running;
    private int _run;

    internal CellLoreCache(Func<IEnumerator, bool> start, Func<int> frame, Action<Exception> report) =>
        (_start, _frame, _report) = (start, frame, report);

    internal void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        CellPages.InventoryChanged += Enqueue;
    }

    internal IReadOnlyList<LoreLine> Read(GameItem cell) =>
        _summaries.TryGetValue(cell, out var lines) ? lines : Pending;

    internal void Enqueue(GameItem cell)
    {
        if (!_enabled) return;
        if (StorageCellTier.FromCellId(cell.identifier) == null)
        {
            _summaries.Remove(cell);
            return;
        }
        if (!BasicCellHandler.TryGetContents(cell, out _, out _) || !CellHealth.Get(cell).IsMountable)
            _summaries.Remove(cell);
        var frame = _frame();
        // Decode may construct cells outside the store inventories. Remember them here and read after decoding.
        if (_pendingCells.TryGetValue(cell, out var queued))
        {
            _queue.Remove(queued.Node);
            _queue.AddLast(queued.Node);
            _pendingCells[cell] = (queued.Node, frame);
        }
        else _pendingCells.Add(cell, (_queue.AddLast(cell), frame));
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
        CellPages.InventoryChanged -= Enqueue;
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
            while (run == _run && _queue.First is { } first)
            {
                if (SaveManager.IsDecoding || _pendingCells[first.Value].Frame == _frame())
                {
                    yield return null;
                    start = Stopwatch.GetTimestamp();
                    continue;
                }
                var cell = first.Value;
                _queue.RemoveFirst();
                _pendingCells.Remove(cell);
                var version = BasicCellHandler.Version(cell);
                using var steps = Refresh(cell, version).GetEnumerator();
                while (CanDrain(run) && Advance(cell, version, steps))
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

    private bool Advance(GameItem cell, long version, IEnumerator<int> steps)
    {
        try { return steps.MoveNext(); }
        catch (Exception error)
        {
            if (version == BasicCellHandler.Version(cell)) Publish(cell, Unavailable);
            _report(error);
            return false;
        }
    }

    private IEnumerable<int> Refresh(GameItem cell, long version)
    {
        if (StorageCellTier.FromCellId(cell.identifier) is not { } tier ||
            cell.unitCount <= 0 || cell is GameItemElement element && element.IsDestroyed()) yield break;
        if (!BasicCellHandler.IsCell(cell) || CellPages.Tabs(cell) is not { } tabs)
        {
            Publish(cell, Unavailable);
            yield break;
        }

        var input = new CellLoreInput { Schema = CellTags.ReadSchema(cell), Health = CellHealth.Get(cell), Tier = tier };
        if (input.Health.IsMountable && !BasicCellHandler.IsLoaded(cell))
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
                    if (BasicCellHandler.Version(cell) != version) break;
                }
            }
            if (complete && BasicCellHandler.Version(cell) == version)
                foreach (var step in BasicCellHandler.LoadSteps(cell, trackRecord: false)) yield return step;
            else if (!complete && input.Health.Status == CellHealthStatus.Available)
                input.Health = new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.InvalidLayout);
        }

        if (BasicCellHandler.Version(cell) != version)
        {
            if (!_pendingCells.ContainsKey(cell)) Enqueue(cell);
            yield break;
        }
        if (input.Health.Status == CellHealthStatus.Available && CellPages.HasExcludedRoots(cell))
            input.Health = new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RestoreFailed);
        if (input.Health.IsMountable && BasicCellHandler.TryGetContents(cell, out _, out var usage))
        {
            input.Usage = usage;
            input.Partition = CellPartitionTags.Read(cell);
            input.Upgrades = CellUpgradeInventory.Read(cell);
            input.ExpansionStage = CellUpgradeInventory.Stage(cell);
        }
        Publish(cell, CellLore.Lines(input));
    }

    private void Publish(GameItem cell, IReadOnlyList<LoreLine> lines)
    {
        _summaries.Remove(cell);
        _summaries.Add(cell, lines);
    }
}
