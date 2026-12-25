using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

// Runs a machine's work in frame slices while keeping its mounted views and job counters consistent between steps.
internal sealed class IoPortSessionRunner
{
    private const int SlotCount = IoPortSettings.SlotsPerBank;
    private const int RetrySeconds = 5;
    private static readonly IActionSource Actor = new MachineSource(IoPortItem.ItemId);
    private static readonly IoPortTransferService TransferService = new();
    private readonly GameItem _machine;
    private readonly NativeNetworkScanner _scanner;
    private readonly StorageService _storage;
    private readonly TransferDiagnostics _diagnostics;
    private readonly IIoPortTuning _tuning;
    private readonly Func<GameItem, GridTransferEnergyPort> _energyOf;
    private readonly Action _postTransferRetry;
    private readonly long _frameBudgetTicks;
    private readonly Action _sleep;
    private readonly Action<int> _retry;
    private readonly HashSet<GameItem> _pendingCompaction = new();
    private (GameItem Cell, GameSlotInventory Slot)? _ejection;
    private IoPortDisplaySnapshot? _display;
    private Session? _session;
    private int _nextSlot;

    internal IoPortSessionRunner(GameItem machine, NativeNetworkScanner scanner, StorageService storage, TransferDiagnostics diagnostics,
        IIoPortTuning tuning, Func<GameItem, GridTransferEnergyPort> energyOf, Action postTransferRetry, long frameBudgetTicks,
        Action sleep, Action<int> retry)
    {
        (_machine, _scanner, _storage, _diagnostics, _tuning, _energyOf) = (machine, scanner, storage, diagnostics, tuning, energyOf);
        (_postTransferRetry, _frameBudgetTicks, _sleep, _retry) = (postTransferRetry, frameBudgetTicks, sleep, retry);
    }

    internal bool HasWork => _session != null;
    private IoPortProgress Progress => _display?.Progress ?? IoPortProgress.Unknown;
    private int Quota => Math.Max(1, _tuning.RootsPerSecond);

    internal bool IsEjecting(GameItem machine, GameItem cell, GameInventory slot) =>
        ReferenceEquals(_machine, machine) && _ejection is { } move && ReferenceEquals(move.Cell, cell) &&
        ReferenceEquals(move.Slot, slot) && move.Slot.childItem == null;

    internal static IoPortDisplaySnapshot ReadDisplay(GameItem machine, bool hasInput, IoPortSessionRunner? runner)
    {
        if (!IoPortNativeState.TryRead(machine, out var state)) return IoPortDisplaySnapshot.SettingsUnavailable;
        if (runner?._display is { } display && display.Settings?.SameAs(state.Settings) == true) return display;
        return InactiveDisplay(state.Settings, hasInput, runner?.Progress ?? IoPortProgress.Unknown);
    }

    internal void UpdateDisplay(IoPortSettings settings, bool hasInput, IoPortProgress? progress) =>
        _display = InactiveDisplay(settings, hasInput, progress ?? Progress);

    internal bool RefreshQuota()
    {
        if (_session is not { } session) return false;
        // A second's quota does not carry over: a session still running gets a fresh one instead of a larger one.
        session.Credits = Quota;
        return true;
    }

    internal bool Start(IoPortBanks banks)
    {
        if (!IoPortNativeState.TryRead(_machine, out var state))
        {
            Sleep(IoPortDisplaySnapshot.SettingsUnavailable);
            return false;
        }
        if (!state.Settings.Running)
        {
            // A machine that paused itself on finishing keeps saying so until the player changes something.
            Sleep(_display is { Status: IoPortRuntimeStatus.Completed } done && done.Settings?.SameAs(state.Settings) == true
                ? done : new IoPortDisplaySnapshot(IoPortRuntimeStatus.Paused, state.Settings, Progress));
            return false;
        }
        if (banks.Left.All(slot => slot.childItem == null))
        {
            Sleep(new IoPortDisplaySnapshot(IoPortRuntimeStatus.Idle, state.Settings, IoPortProgress.Unknown));
            return false;
        }

        _session = new Session(state.Settings, Quota, _nextSlot);
        _nextSlot = (_nextSlot + 1) % SlotCount;
        return true;
    }

    internal bool Suspend()
    {
        if (_session is not { } session) return false;
        // The last frame already checkpointed its changes. Carry forward only the cells due for compaction.
        RememberCompaction(session);
        _session = null;
        return true;
    }

    internal void Interrupt() => _session?.Interrupt();

    // Our own moves report the cells they changed; a change by anything else makes a held view stale.
    internal void OnCellPagesChanged(GameItem cell, bool ownStep)
    {
        if (_session is not { } session || !session.Holds(cell)) return;
        if (ownStep) session.Touch(cell);
        else session.Interrupt();
    }

    // Opens on the first step, moves one slice, then checkpoints the touched cells or closes the session.
    internal void Step(Func<GameItem, IoPortBanks?> findMachine, long slice)
    {
        if (_session is not { } session) return;
        try
        {
            if (findMachine(_machine) is not { } banks || !IoPortNativeState.TryRead(_machine, out var state) ||
                !state.Settings.SameAs(session.Settings) || session.Interrupted)
            {
                Drop(null, session, retrySeconds: 0, "settings_changed");
                return;
            }
            if (session.Mounted == null)
            {
                if (!Open(banks, session)) return;
            }
            else if (!session.ViewsAreCurrent())
            {
                Drop(banks, session, retrySeconds: 0, "views_stale");
                return;
            }

            var deadline = Stopwatch.GetTimestamp() + slice;
            Move(banks, session, ref state, deadline);
            if (session.IsFinished(banks)) Close(banks, session, state);
            else Keep(banks, session, state);
        }
        catch (Exception)
        {
            _diagnostics.IoPortFault(-1, IoPortTransferFault.PreflightFailed);
            // Nothing is known about the session's cells after an unexpected failure; read them again next time.
            _storage.Checkpoint(Array.Empty<(GameItem, BasicCellInventory)>());
            foreach (var cell in session.Cells.Keys) BasicCellHandler.Instance.Invalidate(cell);
            _session = null;
            ReportEnd(null, session, "failed", IoPortRuntimeStatus.Faulted);
            Retry(new IoPortDisplaySnapshot(IoPortRuntimeStatus.Faulted, session.Settings, IoPortProgress.Unknown), RetrySeconds);
        }
    }

    private static IoPortDisplaySnapshot InactiveDisplay(IoPortSettings settings, bool hasInput, IoPortProgress progress) =>
        new(!settings.Running ? IoPortRuntimeStatus.Paused : hasInput ? IoPortRuntimeStatus.Working : IoPortRuntimeStatus.Idle,
            settings, progress);

    private void Sleep(IoPortDisplaySnapshot display)
    {
        _display = display;
        _sleep();
    }

    private void Retry(IoPortDisplaySnapshot display, int seconds)
    {
        _display = display;
        _retry(seconds);
    }

    private bool Open(IoPortBanks banks, Session session)
    {
        var started = Stopwatch.GetTimestamp();
        var snapshot = _scanner.Capture(_machine);
        var grid = snapshot.FindGrid(_machine);
        if (TransferService.GetControllerBlock(grid) is { } offline)
        {
            ReportEnd(banks, session, "controller", offline);
            End(new IoPortDisplaySnapshot(offline, session.Settings, Progress), RetrySeconds);
            return false;
        }
        var energy = _energyOf(_machine);
        if (energy.GetFeeSourceBlock(0) is { } unpowered)
        {
            ReportEnd(banks, session, "fee_source", unpowered);
            End(new IoPortDisplaySnapshot(unpowered, session.Settings, Progress), RetrySeconds);
            return false;
        }

        var cells = banks.Left.Select(slot => slot.childItem).Where(cell => cell != null).Cast<GameItem>().ToArray();
        var mounted = _storage.MountCaptured(_machine, snapshot, grid, cells, out var local);
        if (!mounted.Network.Online)
        {
            ReportEnd(banks, session, "network_offline", IoPortRuntimeStatus.Unpowered);
            End(new IoPortDisplaySnapshot(IoPortRuntimeStatus.Unpowered, session.Settings, Progress), RetrySeconds);
            return false;
        }
        session.Opened(mounted, local, energy, Stopwatch.GetTimestamp() - started);
        return true;
    }

    private void Move(IoPortBanks banks, Session session, ref IoPortNativeState state, long deadline)
    {
        var started = Stopwatch.GetTimestamp();
        var settings = session.Settings;
        var rootsPerFee = Math.Max(1, _tuning.RootsPerFee);
        bool HasTime() => Stopwatch.GetTimestamp() < deadline;
        // The first batch of a step runs even when the slice is already spent, and moves at least one root, so a slow
        // start cannot stall the machine.
        var batched = false;
        var next = state;
        TransferProfile.Resume();
        try
        {
            for (var offset = 0; offset < SlotCount && session.Credits > 0 && (!batched || HasTime()); offset++)
            {
                var slot = (session.FirstSlot + offset) % SlotCount;
                if (session.Finished[slot] || banks.Left[slot].childItem is not { } cell) continue;
                if (!TryFindLocal(session.Local, cell, out var inventory) || !TryCellId(cell, out var cellId))
                {
                    session.Status = Prefer(session.Status, IoPortRuntimeStatus.StorageUnavailable);
                    session.Finished[slot] = true;
                    continue;
                }

                var job = new IoPortTransferJob(next.CommittedRoots(slot, cellId), rootsPerFee);
                var cursor = session.Cursors[slot] ??= new IoPortTransferCursor();
                var cellStorage = new InventoryHandler(inventory, inventory.View.Partition,
                    allowInsertion: inventory.View.WriteState != CellWriteState.ExtractOnly);
                var batch = settings.Direction == IoPortDirection.Forward
                    ? TransferService.Transfer(job, cellStorage, session.Mounted!.Storage, Actor, session.Energy!, session.Energy!.GetFeeSourceBlock, session.Credits, HasTime, cursor)
                    : TransferService.Transfer(job, session.Mounted!.Storage, cellStorage, Actor, session.Energy!, session.Energy!.GetFeeSourceBlock, session.Credits, HasTime, cursor);
                batched = true;
                session.Credits -= batch.MovedRoots;
                session.Moved += batch.MovedRoots;
                session.Last[slot] = batch;
                session.Batches[slot]++;
                var timeHalt = IsTimeHalt(batch);
                if (timeHalt) session.TimeHalts[slot]++;
                next = next.WithJob(slot, cellId, job.CommittedRootCount);
                if (!timeHalt) session.Status = Prefer(session.Status, batch.Status);
                if (batch.Fault is { } fault)
                {
                    _diagnostics.IoPortFault(slot, fault);
                    if (fault != IoPortTransferFault.StoredRootChanged) _storage.MarkUncertain();
                }
                // A batch stopped only by the time slice or the quota continues; anything else is this second's answer.
                if (batch.Settled || batch.Status != IoPortRuntimeStatus.Working) session.Finished[slot] = true;
            }
        }
        finally
        {
            TransferProfile.Pause();
            session.Steps++;
            session.MoveTicks += Stopwatch.GetTimestamp() - started;
            WriteState(_machine, ref state, next);
        }
    }

    // Keeps what this step changed, so the views stay the cells' contents into the next frame.
    private void Keep(IoPortBanks banks, Session session, IoPortNativeState state)
    {
        var started = Stopwatch.GetTimestamp();
        if (!_storage.Checkpoint(session.TakeTouched()))
        {
            Drop(banks, session, retrySeconds: RetrySeconds, "checkpoint_failed");
            return;
        }
        session.RecordVersions();
        session.KeepTicks += Stopwatch.GetTimestamp() - started;
        // The session still has work, so it is working unless something more serious than waiting stopped a slot.
        _display = new IoPortDisplaySnapshot(session.Moved > 0 ? IoPortRuntimeStatus.Working
                : Prefer(session.Status, IoPortRuntimeStatus.Working),
            session.Settings, Tally(banks, session, state, session.NetworkArea, session.StoredAtOpen).Progress);
    }

    // Ends a session without using its views again. Cells it changed were kept or dropped at its last checkpoint.
    private void Drop(IoPortBanks? banks, Session session, int retrySeconds, string ending)
    {
        ReportEnd(banks, session, ending, session.Moved > 0 ? IoPortRuntimeStatus.Working : session.Status);
        End(new IoPortDisplaySnapshot(session.Moved > 0 ? IoPortRuntimeStatus.Working : session.Status,
            session.Settings, Progress), retrySeconds);
        if (session.Moved > 0) _postTransferRetry();
    }

    private void Close(IoPortBanks banks, Session session, IoPortNativeState state)
    {
        var settings = session.Settings;
        var (progress, done) = Tally(banks, session, state, ReadNetworkArea(session));

        var settled = Stopwatch.GetTimestamp();
        _storage.Settle(session.Mounted!, session.Local);
        var compacted = Stopwatch.GetTimestamp();
        // Removing emptied pages rebuilds a cell's page set, a cost that grows with the cell, and makes the next read
        // start over. It waits until the machine has nothing more to move, or a cell is about to leave, so it runs once
        // per job instead of every second. Uncompacted empty pages hold nothing and change no capacity.
        RememberCompaction(session);
        var finishedWork = session.Moved == 0;
        foreach (var slot in done)
            if (banks.Left[slot].childItem is { } leaving) CompactPending(leaving);
        if (finishedWork) CompactPending();
        var closed = Stopwatch.GetTimestamp();
        _diagnostics.IoPortBatch(session.Moved, session.Quota, session.Steps, session.MountTicks, session.MoveTicks,
            session.KeepTicks + (compacted - settled), closed - compacted);

        var status = session.Credits <= 0 ? IoPortRuntimeStatus.Working : session.Status;
        var slots = session.Moved == 0 ? DescribeSlots(banks, session) : null;
        var ejected = 0;
        foreach (var slot in done)
        {
            switch (Eject(banks, slot))
            {
                case true:
                    ejected++;
                    WriteState(_machine, ref state, state.WithoutJob(slot));
                    break;
                case false:
                    status = Prefer(status, IoPortRuntimeStatus.OutputFull);
                    break;
                default:
                    status = Prefer(status, IoPortRuntimeStatus.Faulted);
                    break;
            }
        }

        ReportEnd(banks, session, "closed", status, slots, ejected);
        _session = null;
        if (session.Moved > 0) _postTransferRetry();
        // Finished: every input cell has gone to the output bank. The machine pauses until the player starts it again.
        if (ejected > 0 && banks.Left.All(slot => slot.childItem == null) &&
            IoPortNativeState.TryWrite(_machine, state, state.WithSettings(settings.WithRunning(false))))
        {
            Sleep(new IoPortDisplaySnapshot(IoPortRuntimeStatus.Completed, settings.WithRunning(false), progress));
            return;
        }
        var display = new IoPortDisplaySnapshot(status, settings, progress);
        Retry(display, session.Moved > 0 || ejected > 0 || status == IoPortRuntimeStatus.Working ? 0 : RetrySeconds);
    }

    private void RememberCompaction(Session session)
    {
        if (session.Mounted == null) return;
        var sources = session.Settings.Direction == IoPortDirection.Forward
            ? session.Local.Select(pair => pair.Cell) : session.Mounted.Cells;
        _pendingCompaction.UnionWith(sources.Where(session.WasTouched));
    }

    // Compacts one pending cell, or all of them when no cell is named.
    private void CompactPending(GameItem? only = null)
    {
        if (only != null)
        {
            if (_pendingCompaction.Remove(only)) _storage.RemoveEmptyPages(only);
            return;
        }
        foreach (var cell in _pendingCompaction.ToArray()) _storage.RemoveEmptyPages(cell);
        _pendingCompaction.Clear();
    }

    // Logs why a session ended having moved nothing, with what each input slot held and how its last batch stopped.
    private void ReportEnd(IoPortBanks? banks, Session session, string ending, IoPortRuntimeStatus status,
        string? slots = null, int ejected = 0)
    {
        if (session.Moved > 0)
        {
            _diagnostics.IoPortMoved(_machine.uniqueId);
            return;
        }
        _diagnostics.IoPortStalled(_machine.uniqueId, ending, session.Settings.Direction.ToString(), status.ToString(),
            () => slots ?? DescribeSlots(banks, session), () => DescribeNetwork(session), ejected, session.Steps,
            session.MoveTicks, _frameBudgetTicks);
    }

    // One entry per occupied input slot, "slot:types/write_state/last_status[/fault][/settled]/batches=B/time_halts=H/
    // keys=K[/refused]", or why its cell was not read. Counts and enum names only, never item data.
    private static string DescribeSlots(IoPortBanks? banks, Session session)
    {
        if (banks == null) return "unknown";
        var slots = new List<string>();
        for (var slot = 0; slot < SlotCount; slot++)
        {
            if (banks.Left[slot].childItem is not { } cell) continue;
            string text;
            if (TryFindLocal(session.Local, cell, out var inventory))
            {
                var cursor = session.Cursors[slot];
                text = $"{slot}:{inventory.View.TypeCount}/{inventory.View.WriteState}/" + (session.Last[slot] is { } last
                    ? last.Status + (last.Fault is { } fault ? "/" + fault : "") + (last.Settled ? "/settled" : "")
                    : "not_run") + $"/batches={session.Batches[slot]}/time_halts={session.TimeHalts[slot]}" +
                    $"/keys={cursor?.Keys?.Count ?? -1}" + (cursor?.Refused == true ? "/refused" : "") +
                    (cursor is { Refusals.Count: > 0 }
                        ? "=" + string.Join("+", cursor.Refusals.Select(pair => pair.Key + ":" + pair.Value))
                        : "");
            }
            else
            {
                var health = CellHealth.Get(cell);
                text = session.Mounted == null ? $"{slot}:not_read" : $"{slot}:unreadable/{health.Status}/{health.Reason}";
            }
            slots.Add(text);
        }
        return slots.Count == 0 ? "none" : string.Join(",", slots);
    }

    // The mounted network cells, "mounted/known" then up to eight
    // "types/type_limit t used/total b write_state[/partition=mode:rules]" entries. Counts and enum names only.
    private static string DescribeNetwork(Session session)
    {
        if (session.Mounted is not { } mounted) return "not_mounted";
        var cells = mounted.Inventories.Take(8).Select(pair =>
        {
            var cell = pair.Inventory;
            var partition = cell.View.Partition;
            return $"{cell.GetStoredItemTypes()}/{cell.GetTotalItemTypes()}t {cell.GetUsedBytes()}/{cell.GetTotalBytes()}b " +
                cell.View.WriteState + (partition.RuleCount > 0 || !partition.IsValid
                    ? $"/partition={partition.Mode}:{partition.RuleCount}" + (partition.IsValid ? "" : ":" + partition.Failure)
                    : "");
        });
        return $"{mounted.Inventories.Count}/{mounted.Network.Cells.Count}" +
            (mounted.Network.StorageUnavailable ? " unavailable" : "") + "; " + string.Join("; ", cells);
    }

    private void End(IoPortDisplaySnapshot display, int retrySeconds)
    {
        _session = null;
        Retry(display, retrySeconds);
    }

    // The area units the network holds, by type, for the progress of filling cells from it. Read from the mounted
    // cells' contents when a session opens and when it closes.
    private static IReadOnlyDictionary<ItemKey, long>? ReadNetworkArea(Session session)
    {
        if (session.Settings.Direction != IoPortDirection.Reverse || session.Mounted == null) return null;
        var area = new Dictionary<ItemKey, long>();
        foreach (var (_, inventory) in session.Mounted.Inventories)
            foreach (var pair in inventory.View.Usage.Types)
                area[pair.Key] = area.TryGetValue(pair.Key, out var sum) ? checked(sum + pair.Value.AreaUnits) : pair.Value.AreaUnits;
        return area;
    }

    // The session's progress over its input cells, and the slots whose cells meet the completion condition. Between
    // reads of the network, what a cell gained since the session opened is taken off the network it can still draw on.
    private (IoPortProgress Progress, List<int> Done) Tally(IoPortBanks banks, Session session, IoPortNativeState state,
        IReadOnlyDictionary<ItemKey, long>? network, IReadOnlyDictionary<GameItem, long>? storedAtOpen = null)
    {
        var done = new List<int>();
        var progress = new ProgressTally(session.Settings.Direction);
        for (var slot = 0; slot < SlotCount; slot++)
        {
            if (banks.Left[slot].childItem is not { } cell || !TryFindLocal(session.Local, cell, out var inventory) ||
                !TryCellId(cell, out var cellId)) continue;
            var gained = storedAtOpen != null && storedAtOpen.TryGetValue(cell, out var opened)
                ? Math.Max(0, inventory.GetStoredItemCount() - opened) : 0;
            progress.Add(state.CommittedRoots(slot, cellId), inventory, network, gained);
            if (TransferService.IsCompletionSatisfied(session.Settings.CompletionMode, inventory, session.Last[slot])) done.Add(slot);
        }
        return (progress.Result, done);
    }

    // True when moved, false when no output slot is free, null when the move could not be verified.
    private bool? Eject(IoPortBanks banks, int slot)
    {
        var input = banks.Left[slot];
        if (input.childItem is not { } cell || !cell.MayRemove() || cell.MaxNumRemove() != 1 || input.IsRemoveLocked())
            return false;
        foreach (var output in banks.Right)
        {
            if (FindPlacement(output) == null) continue;
            var move = ItemMove.Run(NativeItemMove.IntoCheckedSlot(cell, output,
                () => FindPlacement(output),
                () => input.childItem == null && FindPlacement(input, output: false) is { } back ? back : null));
            if (move.Outcome == ItemMoveOutcome.Moved && ReferenceEquals(output.childItem, cell)) return true;
            _diagnostics.IoPortFault(slot, move.Outcome == ItemMoveOutcome.Unchanged ? IoPortTransferFault.PreflightFailed :
                ReferenceEquals(input.childItem, cell) ? IoPortTransferFault.RootReturned : IoPortTransferFault.OwnershipUnverified);
            return move.Outcome == ItemMoveOutcome.Unchanged ? false : null;
        }
        return false;

        GridShape? FindPlacement(GameSlotInventory target, bool output = true)
        {
            if (target.childItem != null || target.childItems.Count != 0 || target.IsInsertLocked()) return null;
            SlotMarker? place;
            if (output) _ejection = (cell, target);
            try { place = target.TryFindOneValidInventorySlot(cell); }
            finally { _ejection = null; }
            return place != null && ReferenceEquals(place.inventory, target) && place.targetItem == null &&
                place.numTransfer == 1 && GeneralHelper.MayOwnershipAcceptItem(cell, target) ? place.itemGridShape : null;
        }
    }

    private static void WriteState(GameItem machine, ref IoPortNativeState state, IoPortNativeState next)
    {
        if (ReferenceEquals(state, next)) return;
        if (IoPortNativeState.TryWrite(machine, state, next)) state = next;
    }

    private static bool TryFindLocal(IReadOnlyList<(GameItem Cell, BasicCellInventory Inventory)> local, GameItem cell,
        [NotNullWhen(true)] out BasicCellInventory? inventory)
    {
        inventory = local.FirstOrDefault(pair => ReferenceEquals(pair.Cell, cell)).Inventory;
        return inventory != null;
    }

    private static bool TryCellId(GameItem cell, out int id)
    {
        id = cell.unitCount == 1 ? cell.GetUniqueID() : 0;
        return id > 0;
    }

    private static bool IsTimeHalt(IoPortBatchResult batch) =>
        batch is { MovedRoots: 0, Status: IoPortRuntimeStatus.Working, Settled: false };

    private static IoPortRuntimeStatus Prefer(IoPortRuntimeStatus current, IoPortRuntimeStatus next) =>
        Severity(next) > Severity(current) ? next : current;

    private static int Severity(IoPortRuntimeStatus status) => status switch
    {
        IoPortRuntimeStatus.Faulted => 7,
        IoPortRuntimeStatus.OutputFull => 6,
        IoPortRuntimeStatus.StorageUnavailable => 5,
        IoPortRuntimeStatus.Unpowered => 4,
        IoPortRuntimeStatus.Working => 3,
        IoPortRuntimeStatus.WaitingForCapacity => 2,
        IoPortRuntimeStatus.NoEligibleContent => 1,
        _ => 0
    };

    // Mounted views stay valid across frames only while no other operation changes the cells.
    private sealed class Session
    {
        private readonly Dictionary<GameItem, long> _versions = new();
        private readonly HashSet<GameItem> _touched = new();
        private readonly HashSet<GameItem> _everTouched = new();

        internal Session(IoPortSettings settings, int quota, int firstSlot) =>
            (Settings, Quota, Credits, FirstSlot) = (settings, quota, quota, firstSlot);

        internal IoPortSettings Settings { get; }
        internal int Quota { get; }
        internal int Credits { get; set; }
        internal int FirstSlot { get; }
        internal MountedNetwork? Mounted { get; private set; }
        // Reverse sessions only: the network's area by type and each input cell's stored area when the session opened.
        internal IReadOnlyDictionary<ItemKey, long>? NetworkArea { get; private set; }
        internal IReadOnlyDictionary<GameItem, long> StoredAtOpen { get; private set; } = new Dictionary<GameItem, long>();
        internal IReadOnlyList<(GameItem Cell, BasicCellInventory Inventory)> Local { get; private set; } =
            Array.Empty<(GameItem, BasicCellInventory)>();
        internal GridTransferEnergyPort? Energy { get; private set; }
        internal Dictionary<GameItem, BasicCellInventory> Cells { get; } = new();
        internal bool[] Finished { get; } = new bool[IoPortSettings.SlotsPerBank];
        internal IoPortBatchResult?[] Last { get; } = new IoPortBatchResult?[IoPortSettings.SlotsPerBank];
        internal int[] Batches { get; } = new int[IoPortSettings.SlotsPerBank];
        // Batches the time slice ended before their first root moved.
        internal int[] TimeHalts { get; } = new int[IoPortSettings.SlotsPerBank];
        internal IoPortRuntimeStatus Status { get; set; } = IoPortRuntimeStatus.NoEligibleContent;
        internal int Moved { get; set; }
        internal int Steps { get; set; }
        internal long MountTicks { get; private set; }
        internal long MoveTicks { get; set; }
        internal long KeepTicks { get; set; }
        internal bool Interrupted { get; private set; }
        internal IoPortTransferCursor?[] Cursors { get; } = new IoPortTransferCursor?[IoPortSettings.SlotsPerBank];

        internal bool WasTouched(GameItem cell) => _everTouched.Contains(cell);

        internal void Opened(MountedNetwork mounted, IReadOnlyList<(GameItem Cell, BasicCellInventory Inventory)> local,
            GridTransferEnergyPort energy, long mountTicks)
        {
            (Mounted, Local, Energy, MountTicks) = (mounted, local, energy, mountTicks);
            foreach (var (cell, inventory) in mounted.Inventories) Cells[cell] = inventory;
            foreach (var (cell, inventory) in local) Cells[cell] = inventory;
            NetworkArea = ReadNetworkArea(this);
            StoredAtOpen = local.ToDictionary(pair => pair.Cell, pair => pair.Inventory.GetStoredItemCount());
            TransferProfile.Reset();
            RecordVersions();
        }

        internal void Interrupt() => Interrupted = true;

        internal bool Holds(GameItem cell) => Cells.ContainsKey(cell);

        internal void Touch(GameItem cell)
        {
            if (!Cells.ContainsKey(cell)) return;
            _touched.Add(cell);
            _everTouched.Add(cell);
        }

        internal IEnumerable<(GameItem Cell, BasicCellInventory Inventory)> TakeTouched()
        {
            var touched = _touched.Select(cell => (cell, Cells[cell])).ToArray();
            _touched.Clear();
            return touched;
        }

        internal void RecordVersions()
        {
            foreach (var cell in Cells.Keys) _versions[cell] = BasicCellHandler.Instance.Version(cell);
        }

        internal bool ViewsAreCurrent() => _versions.All(pair => BasicCellHandler.Instance.Version(pair.Key) == pair.Value) &&
            Cells.All(pair => BasicCellHandler.Instance.IsCurrent(pair.Key, pair.Value.View));

        internal bool IsFinished(IoPortBanks banks) => Credits <= 0 ||
            Enumerable.Range(0, IoPortSettings.SlotsPerBank).All(slot => Finished[slot] || banks.Left[slot].childItem == null);
    }

    // Forward: roots moved against roots still in the input cells; each cell's moved count is its job's verified total.
    // Reverse: how full the input cells are, in area units, against what they can still take: the smaller of their
    // free capacity and the network area their partition accepts. A cell with no room for a new type only counts the
    // types it already holds.
    private sealed class ProgressTally
    {
        private readonly IoPortDirection _direction;
        private long _done;
        private long _remaining;
        private bool _unknown;

        internal ProgressTally(IoPortDirection direction) => _direction = direction;

        internal void Add(long moved, BasicCellInventory cell, IReadOnlyDictionary<ItemKey, long>? network, long gained)
        {
            if (_direction == IoPortDirection.Forward)
            {
                _done += moved;
                var pieces = new KeyCounter();
                cell.GetAvailablePieces(pieces);
                _remaining += pieces.Snapshot().Values.Sum();
                return;
            }
            if (network == null)
            {
                _unknown = true;
                return;
            }
            var partition = cell.View.Partition;
            var newTypes = cell.CanHoldNewItem();
            long accepted = 0;
            foreach (var pair in network)
                if ((newTypes || cell.View.Contains(pair.Key)) && partition.Rejection(pair.Key) == null)
                    accepted = checked(accepted + pair.Value);
            _done = checked(_done + cell.GetStoredItemCount());
            _remaining = checked(_remaining + Math.Min(cell.GetRemainingItemCount(), Math.Max(0, accepted - gained)));
        }

        internal IoPortProgress Result => _unknown ? IoPortProgress.Unknown : IoPortProgress.FromAmounts(_done, _remaining);
    }
}
