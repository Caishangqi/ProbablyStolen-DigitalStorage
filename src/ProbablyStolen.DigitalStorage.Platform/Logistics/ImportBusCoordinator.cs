using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Tracks and schedules import buses. Native events and saves only mark slots dirty; each frame the marked slots run
/// within a shared time budget, and the night window runs every slot of every bus at once. Slots that left items in
/// their target run again when the network changes or an extraction frees room.
/// </summary>
internal sealed class ImportBusCoordinator : IDisposable
{
    /// <summary>The most items one slot hands to storage at a time during the day, matching the native hopper batch.</summary>
    internal const int BatchSize = 64;

    private readonly BusTargetResolver _resolver;
    private readonly BusLayoutDefinition _layout;
    private readonly ImportBusSlotRunner _runner;
    private readonly CategoryLog _transfers;
    private readonly StorageEvents _storage;
    private readonly IDisposable _networkEvents;
    private readonly long _budgetTicks;
    private readonly BusTargetSubscriptions _subscriptions;
    private readonly ImportBusConfigCache _configs = new();
    private bool _postLoadPending;
    private readonly HashSet<GameItem> _buses = new();
    private readonly Queue<(GameItem Bus, int Slot)> _dirty = new();
    private readonly HashSet<(GameItem Bus, int Slot)> _dirtySet = new();
    private readonly HashSet<GameItem> _changed = new();
    private readonly Dictionary<GameItem, Dictionary<int, ImportBusRunResult>> _results = new();
    private readonly Dictionary<GameItem, Dictionary<int, BusTargetStatus>> _targets = new();
    private readonly Dictionary<GameItem, Dictionary<int, BusTargetLoss>> _losses = new();
    private bool _recheckLost;
    private bool _running;
    private bool _disposed;

    internal ImportBusCoordinator(GridNetworkPowerCoordinator power, BusTargetResolver resolver, BusLayoutRegistry layouts,
        CategoryLog transfers, NativeNetworkEvents events, TimeSpan? frameBudget = null)
    {
        if (power == null) throw new ArgumentNullException(nameof(power));
        if (events == null) throw new ArgumentNullException(nameof(events));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        if (layouts == null) throw new ArgumentNullException(nameof(layouts));
        if (!layouts.TryGet(ImportBusLayout.Id, out var layout)) throw new ArgumentException("The import bus layout is missing.", nameof(layouts));
        _layout = layout;
        _transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
        _runner = new ImportBusSlotRunner(power, resolver, events, transfers);
        _budgetTicks = (long)((frameBudget ?? TimeSpan.FromMilliseconds(1)).TotalSeconds * Stopwatch.Frequency);
        _subscriptions = new BusTargetSubscriptions(MarkDirty);
        _storage = new StorageEvents(power.Storage, RetryStuck);
        _networkEvents = events.Subscribe(_ =>
        {
            RetryStuck();
            NotifyTargetsMayRecover();
        });
    }

    /// <summary>
    /// Raised at most once per bus per frame after its slot results or target states changed, for an open window to
    /// redraw.
    /// </summary>
    internal event Action<GameItem>? Changed;

    /// <summary>Gets the bus layout.</summary>
    internal BusLayoutDefinition Layout => _layout;

    /// <summary>Starts tracking a bus created by its factory, including buses restored from a save.</summary>
    internal void Attach(GameItem bus)
    {
        if (_disposed || bus == null || bus.identifier != ImportBusItem.ItemId || !_buses.Add(bus)) return;
        // Placing the bus runs every slot; picking it up stops watching its targets until it is placed again.
        bus.onSlotAddItemFunc += (current, _, _) => MarkAll(current);
        bus.onSlotRemoveItemFunc += (current, _, _) => _subscriptions.ReleaseBus(current);
        var modules = MachineHelper.GetModuleInv(bus);
        if (modules != null)
        {
            modules.onSlotAddItemEndFunc += (_, inventory, _) => OnModulesChanged(inventory);
            modules.onSlotRemoveItemEndFunc += (_, inventory, _) => OnModulesChanged(inventory);
        }
        if (!SaveManager.IsDecoding) MarkAll(bus);
    }

    /// <summary>
    /// Stops tracking a bus. The game has no destroy callback, so a destroyed or sold bus is also detached the next time
    /// it is used and at the night window.
    /// </summary>
    internal void Detach(GameItem bus)
    {
        if (!_buses.Remove(bus)) return;
        _subscriptions.ReleaseBus(bus);
        _configs.Forget(bus);
        _results.Remove(bus);
        _targets.Remove(bus);
        _losses.Remove(bus);
        _changed.Remove(bus);
        // Queued entries of the bus are skipped when dequeued, as they are no longer marked.
        _dirtySet.RemoveWhere(entry => ReferenceEquals(entry.Bus, bus));
    }

    /// <summary>Forgets every bus, watch and result before a save loads; restored buses attach again.</summary>
    internal void Clear()
    {
        _subscriptions.Clear();
        _configs.Clear();
        _buses.Clear();
        _dirty.Clear();
        _dirtySet.Clear();
        _changed.Clear();
        _results.Clear();
        _targets.Clear();
        _losses.Clear();
        _recheckLost = false;
        _postLoadPending = false;
        _resolver.ResetSession();
    }

    internal void QueuePostLoad() => _postLoadPending = true;

    internal ImportBusReadResult ReadConfig(GameItem bus) => _configs.Read(bus);

    internal ImportBusReadResult ReadConfig(GameItem bus, out ImportBusTags tags) => _configs.Read(bus, out tags);

    /// <summary>Rotates the anonymous-slot session token when starting a new game.</summary>
    internal void ResetSession() => _resolver.ResetSession();

    /// <summary>Coalesces an event-driven recheck of recoverable lost targets onto the next frame.</summary>
    internal void NotifyTargetsMayRecover()
    {
        if (!_disposed && !_running && !SaveManager.IsDecoding) _recheckLost = true;
    }

    internal void OnItemTreeDecoded(GameItem root)
    {
        if (_disposed) return;
        _resolver.RegisterDecodedTree(root);
        if (!SaveManager.IsDecoding) _recheckLost = true;
    }

    internal void OnInventoryCreated(GameInventory grid)
    {
        if (_disposed) return;
        _resolver.RegisterInventory(grid);
        if (!SaveManager.IsDecoding) _recheckLost = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _networkEvents.Dispose();
        _storage.Dispose();
        Clear();
    }

    /// <summary>Runs every slot of a bus on a later frame, as after its configuration was saved.</summary>
    internal void MarkAll(GameItem bus)
    {
        if (bus == null || !_buses.Contains(bus)) return;
        var read = _configs.Read(bus);
        if (read.State != ImportBusConfigState.Readable) return;
        foreach (var slot in read.Config.Slots) MarkDirty(bus, slot.Ordinal);
    }

    /// <summary>Runs one slot on a later frame; marking the same slot twice runs it once.</summary>
    internal void MarkDirty(GameItem bus, int slot)
    {
        if (bus == null || !_dirtySet.Add((bus, slot))) return;
        _dirty.Enqueue((bus, slot));
    }

    /// <summary>Runs marked slots until this frame's shared budget is spent; the rest wait for the next frame.</summary>
    internal void OnFrame()
    {
        if (SaveManager.IsDecoding) return;
        if (_postLoadPending)
        {
            _postLoadPending = false;
            foreach (var bus in _buses.ToArray())
                if (!IsGone(bus)) MarkAll(bus);
        }
        if (MapUIManager.Instance != null && MapUIManager.Instance.IsOutside) return;
        if (_recheckLost)
        {
            _recheckLost = false;
            QueueRecoverableLostTargets();
        }

        if (_dirty.Count == 0) return;
        var started = Stopwatch.GetTimestamp();
        _running = true;
        try
        {
            while (_dirty.Count > 0 && Stopwatch.GetTimestamp() - started < _budgetTicks)
            {
                var entry = _dirty.Dequeue();
                if (!_dirtySet.Remove(entry)) continue;
                if (RunSlot(entry.Bus, entry.Slot, BatchSize)) MarkDirty(entry.Bus, entry.Slot);
            }
        }
        finally
        {
            _running = false;
            Flush();
        }
    }

    /// <summary>
    /// Runs every slot of every bus once the night's native item callbacks have finished. The night has no frame to
    /// spread over, so each slot runs until it has nothing more to store.
    /// </summary>
    internal void OnNightWindow()
    {
        if (SaveManager.IsDecoding) return;
        _recheckLost = false;
        _resolver.Invalidate();
        _running = true;
        try
        {
            foreach (var bus in _buses.ToArray())
            {
                if (IsGone(bus))
                {
                    Detach(bus);
                    continue;
                }

                var read = _configs.Read(bus);
                if (read.State != ImportBusConfigState.Readable) continue;
                foreach (var slot in read.Config.Slots)
                    // Each pass stores at least one item or stops, so the loop ends.
                    while (RunSlot(bus, slot.Ordinal, int.MaxValue)) { }
            }

            _dirty.Clear();
            _dirtySet.Clear();
        }
        finally
        {
            _running = false;
            Flush();
        }
    }

    internal OverflowOutcome RouteOverflow(GameInventory? source, GameItem? item)
    {
        if (_disposed || _running || SaveManager.IsDecoding || source == null || item == null ||
            MapUIManager.Instance != null && MapUIManager.Instance.IsOutside ||
            item.parentInventory != null || !DetachedOverflowRoot.IsLive(item) || _buses.Count == 0)
            return OverflowOutcome.PendingFallback;

        _running = true;
        DetachedOverflowRoot? root = null;
        try
        {
            root = new DetachedOverflowRoot(item, DetachedOverflowRoot.ReadIdentity);
            var outcome = ImportBusOverflowRouter.Route(_buses.Where(IsPlaced), bus => bus.GetUniqueID(),
                bus => _configs.Read(bus).Config.Slots.Select(slot => slot.Ordinal),
                (bus, ordinal) => OfferOverflow(source, root, bus, ordinal));
            if (outcome == OverflowOutcome.PendingFallback) outcome = root.Observe();
            ReportOverflow(root, outcome);
            return outcome;
        }
        catch (Exception error)
        {
            if (root == null)
            {
                _transfers.Warning("bus_overflow_failed", $"Could not read the overflow remainder ({error.GetType().Name}).");
                return OverflowOutcome.PendingFallback;
            }
            root.Record(error);
            var outcome = root.Observe();
            ReportOverflow(root, outcome);
            return outcome;
        }
        finally
        {
            _running = false;
        }
    }

    private OverflowOutcome OfferOverflow(GameInventory source, DetachedOverflowRoot root, GameItem bus, int ordinal)
    {
        var outcome = root.Observe();
        if (outcome != OverflowOutcome.PendingFallback) return outcome;
        try
        {
            if (ordinal >= _layout.StageFor(ImportBusItem.ModuleCount(bus)).SlotCount) return OverflowOutcome.PendingFallback;
            var read = _configs.Read(bus);
            if (read.State != ImportBusConfigState.Readable || !read.Config.TryGet(ordinal, out var slot) ||
                !ImportBusOverflowRouter.LinksSource(slot, source, key => _resolver.TryResolve(key, out var target, out _) ? target : null))
                return OverflowOutcome.PendingFallback;

            // MayRemove always refuses a detached root. Inventory removal checks belong to the placed-root path.
            if (BusItemExtractionGuard.DetachedRefusal(root.Item) != null || root.Identify() is not { } itemKey ||
                !_configs.Filter(bus, slot).Admits(itemKey)) return OverflowOutcome.PendingFallback;
            if (!IsUnlocked(bus, ordinal) || !_configs.Read(bus).Config.TryGet(ordinal, out var current) || !ReferenceEquals(slot, current))
                return OverflowOutcome.PendingFallback;
            return _runner.StoreOverflow(bus, root);
        }
        catch (Exception error)
        {
            root.Record(error);
            return root.Observe();
        }
    }

    private bool IsUnlocked(GameItem bus, int ordinal) =>
        IsPlaced(bus) && ordinal < _layout.StageFor(ImportBusItem.ModuleCount(bus)).SlotCount;

    private bool IsPlaced(GameItem bus) => _buses.Contains(bus) && !IsGone(bus) &&
        bus.parentInventory is GameGridInventory parent && parent.childItems.Any(candidate => ReferenceEquals(candidate, bus)) &&
        GeneralHelper.IsItemOwned(bus);

    private void ReportOverflow(DetachedOverflowRoot root, OverflowOutcome outcome)
    {
        if (outcome == OverflowOutcome.StoppedUnsafe)
            _transfers.Error("bus_overflow_unsafe", "Import bus overflow changed the remainder or its ownership. Native fallback was stopped.");
        if (root.Error is { } error)
            _transfers.Warning("bus_overflow_failed", $"Import bus overflow ended with {outcome} ({error.GetType().Name}).");
    }

    /// <summary>Gets the latest target state of each slot that ran since loading.</summary>
    internal IReadOnlyDictionary<int, BusTargetStatus> Targets(GameItem bus) =>
        _targets.TryGetValue(bus, out var targets) ? new Dictionary<int, BusTargetStatus>(targets) : new Dictionary<int, BusTargetStatus>();

    /// <summary>Gets the latest run result of each slot that ran since loading.</summary>
    internal IReadOnlyDictionary<int, ImportBusRunResult> Results(GameItem bus) =>
        _results.TryGetValue(bus, out var results) ? new Dictionary<int, ImportBusRunResult>(results) : new Dictionary<int, ImportBusRunResult>();

    /// <summary>Saves a configuration and runs its slots; refused when the stored tags cannot be read.</summary>
    internal bool Save(GameItem bus, ImportBusTags expected, ImportBusConfig config)
    {
        if (!ImportBusNativeState.TryWrite(bus, expected, config)) return false;
        // Slots that lost their link stop watching their old grid now; linked ones are watched again when they run.
        foreach (var slot in Enumerable.Range(0, _layout.Stages[_layout.MaxStage].SlotCount))
            if (!config.TryGet(slot, out var stored) || stored.Target == null)
            {
                _subscriptions.Release(bus, slot);
                if (_targets.TryGetValue(bus, out var targets)) targets.Remove(slot);
                if (_losses.TryGetValue(bus, out var losses)) losses.Remove(slot);
            }
        MarkAll(bus);
        return true;
    }

    private void OnModulesChanged(GameInventory inventory)
    {
        if (SaveManager.IsDecoding || inventory.GetParentItem() is not { identifier: ImportBusItem.ItemId } bus) return;
        MarkAll(bus);
        _changed.Add(bus);
        Flush();
    }

    /// <summary>
    /// Runs again the slots whose last run left items behind. A store of this coordinator's own only takes room, so
    /// the signals it causes are ignored.
    /// </summary>
    private void RetryStuck()
    {
        if (_running || SaveManager.IsDecoding) return;
        foreach (var (bus, results) in _results)
        foreach (var (ordinal, result) in results)
            if (result.HasStuck) MarkDirty(bus, ordinal);
    }

    /// <summary>Runs one slot; returns true when more items may be waiting because the batch was full.</summary>
    private bool RunSlot(GameItem bus, int ordinal, int limit)
    {
        if (!_buses.Contains(bus)) return false;
        if (IsGone(bus))
        {
            Detach(bus);
            return false;
        }

        if (bus.parentInventory == null) return false;
        // The shop is not simulated while the player is away; the native hopper skips the same way.
        if (MapUIManager.Instance != null && MapUIManager.Instance.IsOutside) return false;
        var read = _configs.Read(bus);
        if (read.State != ImportBusConfigState.Readable || !read.Config.TryGet(ordinal, out var slot) || slot.Target is not { } key ||
            ordinal >= _layout.StageFor(ImportBusItem.ModuleCount(bus)).SlotCount)
        {
            _subscriptions.Release(bus, ordinal);
            return false;
        }

        if (!_resolver.TryResolve(key, out var grid, out var loss) || grid == null)
        {
            _subscriptions.Release(bus, ordinal);
            SetLoss(bus, ordinal, loss);
            if (SetTarget(bus, ordinal, BusTargetStatus.Lost))
                _transfers.Info("bus_target_lost", $"Import bus slot {ordinal} target lost ({loss}).");
            return false;
        }

        SetLoss(bus, ordinal, BusTargetLoss.None);
        SetTarget(bus, ordinal, BusTargetStatus.Connected);
        _subscriptions.Ensure(grid, bus, ordinal);
        var (result, more) = _runner.Run(bus, grid, slot, _configs.Filter(bus, slot), limit);
        Record(bus, ordinal, result);
        return more;
    }

    private static bool IsGone(GameItem bus) =>
        bus.unitCount <= 0 || bus is GameItemElement element && element.IsDestroyed();

    private void SetLoss(GameItem bus, int ordinal, BusTargetLoss loss)
    {
        if (loss == BusTargetLoss.None)
        {
            if (_losses.TryGetValue(bus, out var existing)) existing.Remove(ordinal);
            return;
        }

        if (!_losses.TryGetValue(bus, out var losses)) _losses[bus] = losses = new Dictionary<int, BusTargetLoss>();
        losses[ordinal] = loss;
    }

    private void QueueRecoverableLostTargets()
    {
        _resolver.Invalidate();
        foreach (var (bus, targets) in _targets)
        {
            if (!_buses.Contains(bus) || IsGone(bus) || bus.parentInventory == null) continue;
            var read = _configs.Read(bus);
            if (read.State != ImportBusConfigState.Readable) continue;
            var limit = _layout.StageFor(ImportBusItem.ModuleCount(bus)).SlotCount;
            _losses.TryGetValue(bus, out var losses);
            foreach (var (ordinal, status) in targets)
            {
                if (status != BusTargetStatus.Lost || ordinal >= limit) continue;
                if (losses != null && losses.TryGetValue(ordinal, out var loss) && loss == BusTargetLoss.SessionExpired) continue;
                if (!read.Config.TryGet(ordinal, out var slot) || slot.Target is not { } key) continue;
                if (_resolver.CanResolve(key)) MarkDirty(bus, ordinal);
            }
        }
    }

    private bool SetTarget(GameItem bus, int ordinal, BusTargetStatus status)
    {
        if (!_targets.TryGetValue(bus, out var targets)) _targets[bus] = targets = new Dictionary<int, BusTargetStatus>();
        var changed = !targets.TryGetValue(ordinal, out var previous) || previous != status;
        targets[ordinal] = status;
        if (changed) _changed.Add(bus);
        return changed;
    }

    private void Record(GameItem bus, int ordinal, ImportBusRunResult result)
    {
        if (!_results.TryGetValue(bus, out var results)) _results[bus] = results = new Dictionary<int, ImportBusRunResult>();
        if (results.TryGetValue(ordinal, out var previous) && previous.Equals(result)) return;
        results[ordinal] = result;
        _changed.Add(bus);
    }

    private void Flush()
    {
        if (_changed.Count == 0) return;
        var buses = _changed.ToArray();
        _changed.Clear();
        foreach (var bus in buses) Changed?.Invoke(bus);
    }

    /// <summary>Holds the extraction subscription so it can be removed again.</summary>
    private sealed class StorageEvents : IDisposable
    {
        private readonly StorageService _storage;
        private readonly Action _handler;

        internal StorageEvents(StorageService storage, Action handler)
        {
            (_storage, _handler) = (storage, handler);
            _storage.Extracted += _handler;
        }

        public void Dispose() => _storage.Extracted -= _handler;
    }
}

/// <summary>Forwards native hooks to the coordinator of the enabled composition.</summary>
public static class ImportBusHooks
{
    private static ImportBusCoordinator? _coordinator;

    internal static IDisposable Attach(ImportBusCoordinator coordinator)
    {
        if (_coordinator != null) throw new InvalidOperationException("An import bus coordinator is already attached.");
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        return new Registration(coordinator);
    }

    /// <summary>Lets linked buses take a remainder after the original hopper route ran.</summary>
    public static bool AfterNativeOverflow(GameInventory grid, GameItem item, bool ranNative, bool nativeReentry, bool nativeHandled)
    {
        if (!ImportBusOverflowRouter.CanOffer(ranNative, nativeReentry, nativeHandled) || _coordinator == null)
            return nativeHandled;
        // The native boolean also stops fallback when another attempt would be unsafe.
        return ImportBusOverflowRouter.StopsFallback(_coordinator.RouteOverflow(grid, item));
    }

    /// <summary>Called after the night's last native hopper window.</summary>
    public static void OnNightWindow() => _coordinator?.OnNightWindow();

    /// <summary>Called after native or third-party code decodes a saved item tree.</summary>
    public static void OnItemTreeDecoded(GameItem root) => _coordinator?.OnItemTreeDecoded(root);

    /// <summary>Called after native or third-party code constructs a grid or slot inventory.</summary>
    public static void OnInventoryCreated(GameInventory grid) => _coordinator?.OnInventoryCreated(grid);

    private sealed class Registration : IDisposable
    {
        private ImportBusCoordinator? _owned;
        internal Registration(ImportBusCoordinator coordinator) => _owned = coordinator;
        public void Dispose()
        {
            if (ReferenceEquals(_coordinator, _owned)) _coordinator = null;
            _owned = null;
        }
    }
}
