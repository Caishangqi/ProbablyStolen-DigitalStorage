using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

/// <summary>
/// Runs IO Port transfers during regular gameplay. A machine sleeps while it has no input cell or is paused, and
/// slot, setting, module and network events wake it. An awake machine moves a bounded batch each game second.
/// </summary>
internal sealed class IoPortCoordinator : IDisposable
{
    private const int SlotCount = IoPortSettings.SlotsPerBank;
    private readonly NativeNetworkScanner _scanner;
    private readonly StorageService _storage;
    private readonly TransferDiagnostics _diagnostics;
    private readonly Action _postTransferRetry;
    private readonly Func<int> _frameCount;
    private readonly Func<GameItem, IoPortBanks?> _findMachine;
    private readonly IIoPortTuning _tuning;
    private readonly Func<GameItem, GridTransferEnergyPort> _energyOf;
    // Every IO Port callback of one frame shares this budget, so many machines never add up to a visible hitch.
    private readonly long _frameBudgetTicks;
    private readonly IDisposable _networkEvents;
    private readonly IDisposable _cellContents, _cellPartitions, _cellModules;
    private readonly IDisposable _transferRetry;
    private readonly ConditionalWeakTable<GameItem, IoPortBanks> _banks = new();
    private readonly Dictionary<GameItem, Runtime> _runtime = new();
    private PlayerStore? _store;
    private StoreStation? _station;
    private EmporiumEntry? _entry;
    private int _frame = -1;
    private long _frameSpent;
    private bool _running;
    private bool _nightSuspended;
    private Runtime? _stepping;
    private bool _disposed;

    internal IoPortCoordinator(NativeNetworkScanner scanner, StorageService storage, TransferDiagnostics diagnostics,
        NativeNetworkEvents events, IIoPortTuning tuning, Func<int> frameCount, Func<GameItem, GridTransferEnergyPort> energyOf,
        TimeSpan? frameBudget = null)
    {
        _energyOf = energyOf ?? throw new ArgumentNullException(nameof(energyOf));
        _frameBudgetTicks = (long)((frameBudget ?? TimeSpan.FromMilliseconds(2)).TotalSeconds * Stopwatch.Frequency);
        (_scanner, _storage, _diagnostics) = (scanner, storage, diagnostics);
        _postTransferRetry = events.PostTransferRetry;
        _findMachine = FindMachine;
        _frameCount = frameCount ?? throw new ArgumentNullException(nameof(frameCount));
        _tuning = tuning ?? throw new ArgumentNullException(nameof(tuning));
        _networkEvents = events.Subscribe(OnNetworkChanged);
        _transferRetry = events.SubscribeTransferRetry(RouseWaiting);
        _cellModules = events.SubscribeCellChange<CellModulesChanged>(change => OnCellSettingsChanged(change.Cell));
        _cellPartitions = events.SubscribeCellChange<CellPartitionCommitted>(change => OnCellSettingsChanged(change.Cell));
        _cellContents = events.SubscribeCellChange<CellContentsChanged>(change =>
        {
            if (change.UsageChanged) OnCellPagesChanged(change.Cell);
        });
    }

    // Bind only from the initialized new-game or late-load lifecycle hook. Factory attachment may precede this hook.
    internal void StartRun(PlayerStore store, StoreStation station)
    {
        EndRun();
        if (_disposed || SaveManager.IsDecoding || EmporiumEntry.Instance == null || !PlayerStore.HasInstance ||
            !ReferenceEquals(PlayerStore.Instance, store)) return;
        (_store, _station, _entry) = (store, station, EmporiumEntry.Instance);
    }

    internal void EndRun()
    {
        _runtime.Clear();
        _nightSuspended = false;
        (_store, _station, _entry, _stepping) = (null, null, null, null);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _networkEvents.Dispose();
        _transferRetry.Dispose();
        _cellModules.Dispose();
        _cellPartitions.Dispose();
        _cellContents.Dispose();
        EndRun();
    }

    internal void Attach(GameItem machine, IReadOnlyList<GameSlotInventory> left, IReadOnlyList<GameSlotInventory> right)
    {
        if (_disposed) return;
        if (machine.identifier != IoPortItem.ItemId || left.Count != SlotCount || right.Count != SlotCount ||
            left.Concat(right).Distinct().Count() != SlotCount * 2)
            throw new ArgumentException("An IO Port must have two distinct six-slot banks.");
        Detach(machine);
        _banks.Add(machine, new IoPortBanks(left.ToArray(), right.ToArray()));
    }

    internal void Detach(GameItem machine)
    {
        _banks.Remove(machine);
        _runtime.Remove(machine);
    }

    /// <summary>Wakes the machine after its cells or modules changed; called from native End callbacks.</summary>
    internal void Wake(GameItem machine)
    {
        if (_runtime.TryGetValue(machine, out var runtime)) runtime.Wake();
    }

    internal bool IsEjecting(GameItem machine, GameItem cell, GameInventory slot) =>
        _stepping?.Runner.IsEjecting(machine, cell, slot) == true;

    internal IoPortDisplaySnapshot ReadDisplay(GameItem machine) =>
        IoPortSessionRunner.ReadDisplay(machine, HasInput(machine), _runtime.TryGetValue(machine, out var runtime) ? runtime.Runner : null);

    /// <summary>Changes the settings; a direction change starts new jobs.</summary>
    internal bool TryChangeSettings(GameItem machine, Func<IoPortSettings, IoPortSettings> change)
    {
        if (_running || !IoPortNativeState.TryRead(machine, out var state)) return false;
        var settings = change(state.Settings);
        if (!IoPortNativeState.TryWrite(machine, state, state.WithSettings(settings))) return false;
        UpdateDisplay(machine, settings);
        return true;
    }

    /// <summary>Ends the current work: every fee counter restarts and the machine pauses. Moved items stay moved.</summary>
    internal bool Cancel(GameItem machine)
    {
        if (_running || !IoPortNativeState.TryRead(machine, out var state)) return false;
        var settings = state.Settings.WithRunning(false);
        if (!IoPortNativeState.TryWrite(machine, state, state.WithoutJobs().WithSettings(settings))) return false;
        UpdateDisplay(machine, settings, IoPortProgress.Unknown);
        return true;
    }

    internal void SuspendForNight()
    {
        if (_nightSuspended) return;
        _nightSuspended = true;
        foreach (var runtime in _runtime.Values)
            if (runtime.Runner.Suspend()) runtime.Rouse();
    }

    private bool SkipNight()
    {
        if (EnergyCycleHooks.InNight || CurrentConverterHelper.isNightCycle)
        {
            SuspendForNight();
            return true;
        }
        _nightSuspended = false;
        return false;
    }

    internal void OnGameSecond(GameItem machine)
    {
        if (_running || SkipNight() || !RunIsCurrent()) return;
        if (FindMachine(machine) is not { } banks)
        {
            _runtime.Remove(machine);
            return;
        }
        var runtime = GetOrCreateRuntime(machine);
        var frame = _frameCount();
        if (runtime.Runner.RefreshQuota() || !runtime.IsDue()) return;
        if (runtime.Runner.Start(banks)) RunSlice(runtime, frame);
    }

    /// <summary>
    /// Spends the open sessions' quotas a slice at a time. Called once per frame, so a second's work spreads over the
    /// frames that follow its game-second callback instead of landing in one frame.
    /// </summary>
    internal void OnFrame()
    {
        if (_running || SkipNight() || !RunIsCurrent()) return;
        var frame = _frameCount();
        foreach (var runtime in _runtime.Values.Where(runtime => runtime.Runner.HasWork).ToArray())
            RunSlice(runtime, frame);
    }

    private void RunSlice(Runtime runtime, int frame)
    {
        if (!runtime.Runner.HasWork || !TryBeginSlice(frame, out var slice)) return;
        var started = Stopwatch.GetTimestamp();
        _running = true;
        _stepping = runtime;
        try { runtime.Runner.Step(_findMachine, slice); }
        finally
        {
            _running = false;
            _stepping = null;
            _frameSpent += Stopwatch.GetTimestamp() - started;
        }
    }

    private bool TryBeginSlice(int frame, out long slice)
    {
        if (frame != _frame)
        {
            _frame = frame;
            _frameSpent = 0;
        }
        var left = _frameBudgetTicks - _frameSpent;
        var awake = Math.Max(1, _runtime.Values.Count(runtime => runtime.IsAwake));
        slice = Math.Min(left, _frameBudgetTicks / awake);
        return left > 0;
    }

    private Runtime GetOrCreateRuntime(GameItem machine)
    {
        if (!_runtime.TryGetValue(machine, out var runtime))
        {
            runtime = new Runtime(machine, _scanner, _storage, _diagnostics, _tuning, _energyOf, _postTransferRetry, _frameBudgetTicks);
            _runtime.Add(machine, runtime);
        }
        return runtime;
    }

    private void UpdateDisplay(GameItem machine, IoPortSettings settings, IoPortProgress? progress = null)
    {
        var runtime = GetOrCreateRuntime(machine);
        runtime.Runner.UpdateDisplay(settings, HasInput(machine), progress);
        runtime.Wake();
    }

    private bool HasInput(GameItem machine) =>
        _banks.TryGetValue(machine, out var banks) && banks.Left.Any(slot => slot.childItem != null);

    private void OnCellSettingsChanged(GameItem cell)
    {
        foreach (var runtime in _runtime.Values) runtime.Wake();
    }

    private void OnNetworkChanged(NetworkChanged change)
    {
        if (change.Reason is NetworkChangeReason.PowerCycle or NetworkChangeReason.PowerRestored
            or NetworkChangeReason.ItemMetadataChanged)
            RouseWaiting();
        else
            foreach (var runtime in _runtime.Values) runtime.Wake();
    }

    private void RouseWaiting()
    {
        foreach (var runtime in _runtime.Values) runtime.Rouse();
    }

    private void OnCellPagesChanged(GameItem cell)
    {
        foreach (var runtime in _runtime.Values)
            runtime.Runner.OnCellPagesChanged(cell, ReferenceEquals(runtime, _stepping));
    }

    private IoPortBanks? FindMachine(GameItem machine) =>
        machine.identifier == IoPortItem.ItemId && IsOnRunGrid(machine) && _banks.TryGetValue(machine, out var banks) &&
        banks.All.All(slot => ReferenceEquals(slot.GetParentItem(), machine)) ? banks : null;

    private bool RunIsCurrent()
    {
        if (_disposed || SaveManager.IsDecoding || _store == null || _station == null || _entry == null) return false;
        if (EmporiumEntry.Instance == _entry && PlayerStore.HasInstance && ReferenceEquals(PlayerStore.Instance, _store))
            return true;
        EndRun();
        return false;
    }

    private bool IsOnRunGrid(GameItem machine) => _entry is { } entry && NativeNetworkScanner.IsOnStoreGrid(machine, entry);

    // Per-machine scheduling: asleep until an event, or due after a number of callbacks.
    private sealed class Runtime
    {
        private bool _asleep;
        private int _delay;

        internal Runtime(GameItem machine, NativeNetworkScanner scanner, StorageService storage, TransferDiagnostics diagnostics,
            IIoPortTuning tuning, Func<GameItem, GridTransferEnergyPort> energyOf, Action postTransferRetry, long frameBudgetTicks)
        {
            Runner = new IoPortSessionRunner(machine, scanner, storage, diagnostics, tuning, energyOf, postTransferRetry,
                frameBudgetTicks, Sleep, Retry);
        }

        internal IoPortSessionRunner Runner { get; }
        internal bool IsAwake => !_asleep;

        internal bool IsDue()
        {
            if (_asleep) return false;
            if (_delay <= 0) return true;
            _delay--;
            return false;
        }

        // Its cells, modules or settings changed: whatever the open session read no longer holds.
        internal void Wake()
        {
            Rouse();
            Runner.Interrupt();
        }

        // New contents may let a waiting machine move again, without making the open session's views stale.
        internal void Rouse() => (_asleep, _delay) = (false, 0);

        private void Sleep() => _asleep = true;

        private void Retry(int seconds) => (_asleep, _delay) = (false, seconds);
    }
}

internal sealed class IoPortBanks
{
    internal IoPortBanks(GameSlotInventory[] left, GameSlotInventory[] right)
    {
        Left = left;
        Right = right;
        All = left.Concat(right).ToArray();
    }

    internal GameSlotInventory[] Left { get; }
    internal GameSlotInventory[] Right { get; }
    internal GameSlotInventory[] All { get; }
}
