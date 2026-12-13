using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Events;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Keeps the cells' loaded contents in step with changes that game code and other mods make to stored items.
/// <list type="bullet">
/// <item>A report only marks: it drops the root's kept type and saved hint, moves the cell's version so held views and
/// terminal sums notice, and queues the root. Native callbacks are never made to read.</item>
/// <item>A cell's queued roots are checked when the cell is next read (<see cref="EnsureCurrent"/>), when every queued
/// cell is checked at once (<see cref="ReconcileAll"/>), and on the next main-thread turn otherwise. A check updates
/// only the changed roots' slots (<see cref="StoredRootReconciler"/>).</item>
/// <item>Listeners hear of changed cells on the next turn, never inside the read that asked for the check; after
/// <see cref="ReconcileAll"/> they hear at once.</item>
/// </list>
/// Changes made while this mod reads a stored item are left to <see cref="StoredItemReadScope"/>, and this mod's own
/// moves run silenced (<see cref="Silence"/>): the move confirms the moved root itself.
/// </summary>
public sealed class StoredItemChangePipeline
{
    private static StoredItemChangePipeline? _current;
    private static int _quiet;
    private readonly Func<GameItem, (GameItem Cell, GameItem Root)?> _locate;
    private readonly Func<bool> _paused;
    private readonly Action<Action> _schedule;
    private readonly StoredRootReconciler _reconciler;
    private readonly Action<GameItem> _cellChanged;
    private readonly Action _contentsChanged;
    private readonly StoredItemChangeQueue _queue = new();
    private readonly HashSet<GameItem> _changed = new(ReferenceEquality<GameItem>.Instance);
    private bool _scheduled;
    private bool _closed;

    /// <param name="locate">Finds the cell and stored root an item belongs to, or null for an item not in storage.</param>
    /// <param name="paused">Whether changes are ignored, such as while a save decodes.</param>
    /// <param name="schedule">Runs an action on a later main-thread turn.</param>
    /// <param name="reconciler">Brings a cell's contents up to date with its changed roots.</param>
    /// <param name="cellChanged">Tells the cell's listeners its contents changed.</param>
    /// <param name="contentsChanged">Runs once after any cell changed; transfers that waited on the old contents can
    /// try again.</param>
    internal StoredItemChangePipeline(Func<GameItem, (GameItem Cell, GameItem Root)?> locate, Func<bool> paused,
        Action<Action> schedule, StoredRootReconciler reconciler, Action<GameItem> cellChanged, Action contentsChanged)
    {
        _locate = locate ?? throw new ArgumentNullException(nameof(locate));
        _paused = paused ?? throw new ArgumentNullException(nameof(paused));
        _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        _reconciler = reconciler ?? throw new ArgumentNullException(nameof(reconciler));
        _cellChanged = cellChanged ?? throw new ArgumentNullException(nameof(cellChanged));
        _contentsChanged = contentsChanged ?? throw new ArgumentNullException(nameof(contentsChanged));
    }

    /// <summary>Gets whether a pipeline is active and not paused; reads are undone only then.</summary>
    internal static bool IsActive => _current is { } current && !current._closed && !current._paused();

    /// <summary>Gets whether changes are noticed: active, and not inside this mod's own move or restore.</summary>
    internal static bool IsWatching => !IsSilenced && IsActive;

    internal static bool IsSilenced => _quiet != 0 || StoredItemReadScope.IsRestoring;

    /// <summary>Starts or, with null, stops noticing changes.</summary>
    internal static void Activate(StoredItemChangePipeline? pipeline) => _current = pipeline;

    /// <summary>Finds the cell and stored root of an item through the active pipeline.</summary>
    internal static (GameItem Cell, GameItem Root)? Locate(GameItem item) => _current?._locate(item);

    /// <summary>Called after native code changed an item's type. Does nothing for an item that is not stored.</summary>
    /// <param name="item">The changed item.</param>
    /// <param name="restorable">Whether a read of the item can undo the change (features and lore, not tags).</param>
    internal static void Report(GameItem? item, bool restorable)
    {
        if (item == null || !IsWatching || _current!._locate(item) is not { } located) return;
        if (StoredItemReadScope.Absorb(located.Root, restorable)) return;
        _current.Mark(located.Cell, located.Root, counted: null);
    }

    internal void OnItemTagsChanged(ItemTagsChanged change)
    {
        if (ReferenceEquals(_current, this)) Report(change.Item, restorable: false);
    }

    /// <summary>Called after native code changed an item's unit count. Does nothing for an item that is not stored.</summary>
    /// <param name="item">The changed item.</param>
    /// <param name="previousUnits">The count before the change.</param>
    public static void ReportUnitCount(GameItem? item, int previousUnits)
    {
        if (item == null || !IsWatching || _current!._locate(item) is not { } located) return;
        var isRoot = ReferenceEquals(item, located.Root);
        // A read compares the root's count when it ends; an item inside a root counts toward the root's type.
        if (StoredItemReadScope.Absorb(located.Root, restorable: isRoot)) return;
        _current.Mark(located.Cell, located.Root,
            isRoot ? BasicCellHandler.Instance.Count(located.Cell, previousUnits) : null);
    }

    /// <summary>
    /// Marks a root that a read changed in a way it could not undo. Inside this mod's own move it is left to the move,
    /// like any other change.
    /// </summary>
    /// <param name="cell">The root's cell.</param>
    /// <param name="root">The root.</param>
    /// <param name="counted">The root's count taken when the read began, when the read changed it; otherwise null.</param>
    internal static void ReportAfterRead(GameItem cell, GameItem root, CountedUnits? counted)
    {
        if (_quiet == 0 && _current is { _closed: false } current) current.Mark(cell, root, counted);
        else StoredRootKeys.Forget(root);
    }

    /// <summary>Checks a cell's changed roots now, before its contents are used.</summary>
    internal static void EnsureCurrent(GameItem cell)
    {
        if (_current is not { _closed: false } current || current._queue.Take(cell) is not { } pending) return;
        if (!current._reconciler.Reconcile(pending)) return;
        current._changed.Add(cell);
        current.ScheduleTurn();
    }

    /// <summary>
    /// Checks every changed cell now, such as before the night's last hopper window reads the network. Listeners
    /// hear of the changes at once.
    /// </summary>
    public static void ReconcileAll() => _current?.CheckAll();

    /// <summary>Ignores changes until disposed; used around this mod's own native moves.</summary>
    internal static Quiet Silence()
    {
        _quiet++;
        return new Quiet();
    }

    /// <summary>Forgets the changes of the game being left, before another one loads.</summary>
    internal void OnGameLoading()
    {
        _queue.Clear();
        _changed.Clear();
    }

    /// <summary>Stops checking; marks after this are ignored and a scheduled check does nothing.</summary>
    internal void Close()
    {
        _closed = true;
        OnGameLoading();
        if (ReferenceEquals(_current, this)) Activate(null);
    }

    private void Mark(GameItem cell, GameItem root, CountedUnits? counted)
    {
        if (_closed) return;
        StoredRootKeys.Forget(root);
        // A cell still loading step by step may already have read the old state, so its load starts over.
        if (BasicCellHandler.Instance.TryGetContents(cell, out _, out _)) BasicCellHandler.Instance.NoteChange(cell);
        else CellPages.QueueInventoryChange(cell);
        _queue.Mark(cell, root, counted);
        ScheduleTurn();
    }

    private void CheckAll()
    {
        if (_closed) return;
        foreach (var pending in _queue.TakeAll())
            if (_reconciler.Reconcile(pending)) _changed.Add(pending.Cell);
        if (_changed.Count == 0) return;
        var changed = new List<GameItem>(_changed);
        _changed.Clear();
        foreach (var cell in changed) _cellChanged(cell);
        _contentsChanged();
    }

    private void ScheduleTurn()
    {
        if (_scheduled) return;
        _scheduled = true;
        _schedule(() =>
        {
            _scheduled = false;
            CheckAll();
        });
    }

    internal readonly struct Quiet : IDisposable
    {
        public void Dispose() => _quiet--;
    }
}
