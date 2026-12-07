using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Events;

/// <summary>Publishes confirmed entries after the native move and its callers finish on the main thread.</summary>
internal sealed class StoredItemEvents : IDisposable
{
    private readonly StorageEventBus _bus;
    private readonly Action<Action> _schedule;
    private readonly Action<Exception> _reportError;
    private readonly List<ItemStored> _pending = new();
    private long _run;
    private bool _queued;
    private bool _disposed;

    internal StoredItemEvents(StorageEventBus bus, Action<Action> schedule, Action<Exception> reportError) =>
        (_bus, _schedule, _reportError) = (bus, schedule, reportError);

    internal void Queue(ItemStored entry)
    {
        if (_disposed || SaveManager.IsDecoding) return;
        _pending.Add(entry);
        if (_queued) return;
        _queued = true;
        var run = _run;
        try { _schedule(() => Flush(run)); }
        catch (Exception error)
        {
            Reset();
            _reportError(error);
        }
    }

    private void Flush(long run)
    {
        if (_disposed || run != _run) return;
        var entries = _pending.ToArray();
        _pending.Clear();
        _queued = false;
        foreach (var entry in entries)
        {
            if (_disposed || run != _run || SaveManager.IsDecoding) return;
            try
            {
                var root = entry.Root;
                if (root.unitCount == entry.Units && NativeItemMove.IsSafe(root) &&
                    root.parentInventory is { } page &&
                    page.childItems.Count(item => ReferenceEquals(item, root)) == 1 &&
                    ReferenceEquals(CellPages.CellOfStored(root, out _), entry.Cell)) _bus.Post(entry);
            }
            catch (Exception error) { _reportError(error); }
        }
    }

    internal void Reset()
    {
        _run++;
        _queued = false;
        _pending.Clear();
    }

    public void Dispose()
    {
        _disposed = true;
        Reset();
    }
}
