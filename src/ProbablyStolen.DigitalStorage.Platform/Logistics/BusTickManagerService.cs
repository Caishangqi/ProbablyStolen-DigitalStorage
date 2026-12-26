using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Tracks every placed bus and schedules its work. Native events and saves only mark slots dirty; each frame the
/// marked slots run within a shared time budget, and the native night windows run the buses at fixed points of the
/// night. Network changes are passed to every bus, which decides by what it waits for whether to run again.
/// </summary>
internal sealed class BusTickManagerService : IDisposable
{
    // The store's nightly sequence calls windows 1, 2 and 3: the first before the machines' night cycle, the third
    // after every late cycle callback.
    private const int FirstNightWindow = 1;
    private const int LastNightWindow = 3;
    internal const int ConfigsPerMaintenancePass = 8;

    private readonly BusLayoutDefinition _layout;
    private readonly NativeNetworkScanner _scanner;
    private readonly GridImportStrategy _importStrategy;
    private readonly GridExportStrategy _exportStrategy;
    private readonly IFluidBusStrategy _fluidStrategy;
    private readonly BusConfigCache _importConfigs = new(ImportBusTagFormat.Instance, IOBusKind.Import);
    private readonly BusConfigCache _exportConfigs = new(ExportBusTagFormat.Instance, IOBusKind.Export);
    private readonly StorageEvents _storage;
    private readonly IDisposable _networkEvents;
    private readonly IDisposable _transferRetry;
    private readonly IDisposable _itemTagsChanged;
    private readonly IDisposable _fluidContentsChanged;
    private readonly IDisposable _cellContentsChanged;
    private readonly IDisposable _cellPartitionCommitted;
    private readonly long _budgetTicks;
    private readonly Func<int>? _readExportBusDayBatchSize;
    private readonly Dictionary<GameItem, IOBusPart> _parts = new();
    private readonly BusWorkQueue<IOBusPart> _dirty = new();
    private readonly HashSet<GameItem> _changed = new();
    private readonly Queue<IOBusPart> _configMaintenance = new();
    private readonly HashSet<IOBusPart> _pendingConfigs = new();
    private IBusQuantityPolicyProvider? _quantities;

    private bool _postLoadPending;
    private bool _recheckLost;
    private bool _recheckSourceTargets;
    private bool _running;
    private IOBusPart? _runningPart;
    private bool _disposed;

    internal BusTickManagerService(GridNetworkPowerCoordinator power, NativeNetworkScanner scanner, BusTargetResolver resolver,
        BusLayoutRegistry layouts, CategoryLog transfers, NativeNetworkEvents events, StorageEventBus eventBus,
        IFluidBusStrategy fluids, TimeSpan? frameBudget = null, Func<int>? readExportBusDayBatchSize = null)
    {
        if (power == null) throw new ArgumentNullException(nameof(power));
        if (events == null) throw new ArgumentNullException(nameof(events));
        if (eventBus == null) throw new ArgumentNullException(nameof(eventBus));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        Resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        if (layouts == null) throw new ArgumentNullException(nameof(layouts));
        if (!layouts.TryGet(IOBusLayout.Id, out var layout)) throw new ArgumentException("The bus layout is missing.", nameof(layouts));
        _layout = layout;
        Transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
        Scope = new BusTransferScope();
        _importStrategy = new GridImportStrategy(power, events, transfers, Scope);
        _exportStrategy = new GridExportStrategy(power, events, transfers, Scope);
        _fluidStrategy = fluids ?? throw new ArgumentNullException(nameof(fluids));
        _readExportBusDayBatchSize = readExportBusDayBatchSize;
        _budgetTicks = (long)((frameBudget ?? TimeSpan.FromMilliseconds(1)).TotalSeconds * Stopwatch.Frequency);
        Subscriptions = new BusTargetSubscriptions(MarkDirty, Scope);
        _storage = new StorageEvents(power.Storage, OnNetworkChanged, OnStored, OnInventoryPoliciesChanged);

        _networkEvents = events.Subscribe(_ => RetryTransfers());
        _transferRetry = events.SubscribeTransferRetry(RetryTransfers);
        _itemTagsChanged = eventBus.Subscribe<ItemTagsChanged>(OnItemTagsChanged);
        _fluidContentsChanged = eventBus.Subscribe<FluidContentsChanged>(OnFluidContentsChanged);
        _cellContentsChanged = eventBus.Subscribe<CellContentsChanged>(change => OnFluidCellChanged(change.Cell));
        _cellPartitionCommitted = eventBus.Subscribe<CellPartitionCommitted>(change => OnFluidCellChanged(change.Cell));
    }

    /// <summary>
    /// Raised at most once per bus per frame after its slot results or target states changed, for an open window to
    /// redraw.
    /// </summary>
    internal event Action<GameItem>? Changed;

    /// <summary>Gets the slot layout both kinds of bus share.</summary>
    internal BusLayoutDefinition Layout => _layout;

    internal BusTargetResolver Resolver { get; }

    internal BusTargetSubscriptions Subscriptions { get; }

    /// <summary>Gets the saved target of every linked slot of the tracked buses.</summary>
    internal BusLinkIndex<GameItem> Links { get; } = new();

    /// <summary>Gets the marker of running bus moves shared by every bus.</summary>
    internal BusTransferScope Scope { get; }

    internal CategoryLog Transfers { get; }

    internal int GetExportBusDayBatchSize() => Math.Clamp(_readExportBusDayBatchSize?.Invoke() ?? ExportBusPart.DefaultDayBatchSize,
        ExportBusPart.MinimumDayBatchSize, ExportBusPart.MaximumDayBatchSize);

    /// <summary>Starts tracking a bus created by its factory, including buses restored from a save.</summary>
    internal void Attach(GameItem bus, IOBusDefinition definition)
    {
        if (_disposed || bus == null || definition == null || bus.identifier != definition.ItemId || _parts.ContainsKey(bus)) return;
        _parts.Add(bus, definition.Kind switch
        {
            IOBusKind.Import => new ImportBusPart(bus, this, _importConfigs, _importStrategy, _fluidStrategy),
            IOBusKind.Export => new ExportBusPart(bus, this, _exportConfigs, _exportStrategy, _fluidStrategy),
            _ => throw new ArgumentOutOfRangeException(nameof(definition), definition.Kind, "This kind of bus is not available."),
        });
        // Placing the bus runs every slot; picking it up stops watching its targets until it is placed again.
        bus.onSlotAddItemFunc += (current, _, _) => MarkAll(current);
        bus.onSlotRemoveItemFunc += (current, _, _) => Find(current)?.Release();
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
    /// it is used and at the night windows.
    /// </summary>
    internal void Detach(GameItem bus)
    {
        if (bus == null || !_parts.TryGetValue(bus, out var part)) return;
        _parts.Remove(bus);
        part.Release();
        part.Forget();
        Links.Remove(bus);
        _changed.Remove(bus);
        _pendingConfigs.Remove(part);
        // The queued part is skipped when dequeued, as it no longer has dirty slots.
        _dirty.Remove(part);
    }

    internal void RegisterQuantityPolicies(IBusQuantityPolicyProvider provider)
    {
        if (_quantities != null) throw new InvalidOperationException("Quantity policies are already registered.");
        _quantities = provider ?? throw new ArgumentNullException(nameof(provider));
    }

    /// <summary>If quantity limits cannot be read, item-rule transfers stop rather than risk breaking them.</summary>
    internal IBusQuantityPolicySource QuantityPoliciesOf(GameItem bus)
    {
        if (_quantities == null) return BusQuantityPolicySource.Unlimited;
        try
        {
            return _quantities.PoliciesOf(bus);
        }
        catch (Exception error)
        {
            Transfers.Error("bus_quantity_policy_failed", $"Reading bus quantity limits failed ({error.GetType().Name}).");
            return BusQuantityPolicySource.Unreadable;
        }
    }

    /// <summary>Gets the part of a tracked bus, or null.</summary>
    internal IOBusPart? Find(GameItem? bus) => bus != null && _parts.TryGetValue(bus, out var part) ? part : null;

    /// <summary>Forgets every bus, watch and result before a save loads; restored buses attach again.</summary>
    internal void Clear()
    {
        Subscriptions.Clear();
        Links.Clear();
        _importConfigs.Clear();
        _exportConfigs.Clear();
        _parts.Clear();
        _dirty.Clear();
        _changed.Clear();
        _configMaintenance.Clear();
        _pendingConfigs.Clear();
        _recheckLost = false;
        _recheckSourceTargets = false;
        _postLoadPending = false;
        Resolver.ResetSession();
    }

    internal void QueuePostLoad() => _postLoadPending = true;

    /// <summary>Rotates the anonymous-slot session token when starting a new game.</summary>
    internal void ResetSession()
    {
        Resolver.ResetSession();
    }

    /// <summary>Rechecks lost targets on the next frame, searching the store again for the missing ones.</summary>
    internal void NotifyTargetsMayRecover()
    {
        if (_disposed || _running || SaveManager.IsDecoding) return;
        Resolver.Invalidate();
        _recheckLost = true;
    }

    internal void OnItemTreeDecoded(GameItem root)
    {
        if (_disposed) return;
        Resolver.RegisterDecodedTree(root);
        if (!SaveManager.IsDecoding) _recheckLost = true;
    }

    internal void OnInventoryCreated(GameInventory grid)
    {
        if (_disposed) return;
        Resolver.RegisterInventory(grid);
        if (!SaveManager.IsDecoding) _recheckLost = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _networkEvents.Dispose();
        _transferRetry.Dispose();
        _itemTagsChanged.Dispose();
        _fluidContentsChanged.Dispose();
        _cellContentsChanged.Dispose();
        _cellPartitionCommitted.Dispose();
        _storage.Dispose();
        Clear();
    }

    /// <summary>Runs every slot of a bus on a later frame, as after its configuration was saved.</summary>
    internal void MarkAll(GameItem bus)
    {
        if (Find(bus) is not { } part) return;
        if (!part.TryReadWorkConfig(out var config, out _)) return;
        Links.Set(bus, part.Kind, config);
        foreach (var slot in config.Slots) MarkDirty(part, slot.Ordinal);
        part.OnFullRunQueued();
        part.NoteConfigRegistered();
    }

    /// <summary>Runs one slot on a later frame; marking the same slot twice runs it once.</summary>
    internal void MarkDirty(IOBusPart part, int slot)
    {
        if (part == null || !ReferenceEquals(Find(part.Bus), part)) return;
        _dirty.Mark(part, slot);
    }

    private void MarkDirty(GameItem bus, int slot, GameInventory? countSource)
    {
        if (Find(bus) is { } part) _dirty.Mark(part, slot, countSource);
    }

    /// <summary>Records that a bus's results or target states changed, for the window to redraw.</summary>
    internal void NotifyChanged(GameItem bus) => _changed.Add(bus);

    internal void QueueConfigMaintenance(IOBusPart part)
    {
        if (ReferenceEquals(Find(part.Bus), part) && _pendingConfigs.Add(part)) _configMaintenance.Enqueue(part);
    }

    internal void ClearConfigWork(IOBusPart part)
    {
        Links.Remove(part.Bus);
        _dirty.Remove(part);
    }

    private void MaintainConfigs()
    {
        // New requests (including CAS retries) wait behind work that was already queued.
        var count = Math.Min(_configMaintenance.Count, ConfigsPerMaintenancePass);
        for (var index = 0; index < count && _configMaintenance.Count > 0; index++)
        {
            if (_disposed || SaveManager.IsDecoding) return;
            var part = _configMaintenance.Dequeue();
            if (_pendingConfigs.Remove(part)) part.MaintainConfig();
        }
    }

    /// <summary>Runs marked slots until this frame's shared budget is spent; the rest wait for the next frame.</summary>
    internal void OnFrame()
    {
        if (_disposed || _running || SaveManager.IsDecoding) return;
        var profile = Transfers.IsEnabled(LogVerbosity.Verbose);
        var frameStarted = profile ? Stopwatch.GetTimestamp() : 0;
        var items = Resolver.Registry.Items;
        var scansBefore = items.ScanCount;
        var scanTicksBefore = items.ScanTicks;
        var batches = 0;
        var slotsVisited = 0;
        long drainTicks = 0;
        if (_postLoadPending)
        {
            _postLoadPending = false;
            foreach (var part in _parts.Values) QueueConfigMaintenance(part);
        }
        if (_recheckSourceTargets)
        {
            _recheckSourceTargets = false;
            Resolver.Invalidate();
            foreach (var part in _parts.Values.ToArray())
                if (!part.IsGone) MarkAll(part.Bus);
        }
        if (_recheckLost)
        {
            _recheckLost = false;
            QueueRecoverableLostTargets();
        }

        var didWork = false;
        _running = true;
        try
        {
            MaintainConfigs();
            if (MapUIManager.Instance != null && MapUIManager.Instance.IsOutside) return;
            if (_dirty.IsEmpty) return;
            var started = Stopwatch.GetTimestamp();
            bool HasTime() => Stopwatch.GetTimestamp() - started < _budgetTicks;
            _dirty.Drain(HasTime, (part, slots, countSources) =>
            {
                if (!ReferenceEquals(Find(part.Bus), part)) return Array.Empty<int>();
                if (profile)
                {
                    batches++;
                    slotsVisited += slots.Count;
                }
                _runningPart = part;
                var outcome = part.DoBusWork(slots, HasTime, countSources);
                _runningPart = null;
                didWork |= outcome.DidWork;
                if (outcome.DidWork && part.Kind == IOBusKind.Export) WakeOtherKind(part);
                return outcome.Again;
            });
            if (profile) drainTicks = Stopwatch.GetTimestamp() - started;
        }
        finally
        {
            var finishStarted = profile ? Stopwatch.GetTimestamp() : 0;
            FinishWork();
            if (profile)
            {
                var elapsedTicks = Stopwatch.GetTimestamp() - frameStarted;
                if (batches > 0 || elapsedTicks >= _budgetTicks)
                {
                    double Milliseconds(long ticks) => ticks * (1000d / Stopwatch.Frequency);
                    var work = $"batches={batches} slots={slotsVisited} did_work={didWork} pending={!_dirty.IsEmpty}";
                    var timing = FormattableString.Invariant($"total_ms={Milliseconds(elapsedTicks):F3} drain_ms={Milliseconds(drainTicks):F3} finish_ms={Milliseconds(elapsedTicks - (finishStarted - frameStarted)):F3} drain_budget_ms={Milliseconds(_budgetTicks):F3} item_scans={items.ScanCount - scansBefore} item_scan_ms={Milliseconds(items.ScanTicks - scanTicksBefore):F3}");
                    Transfers.Verbose("bus_frame_perf", $"{work} {timing}");
                }
            }
        }
    }

    /// <summary>
    /// Runs the buses at the native hopper windows. The first window comes before the machines' night cycle, so export
    /// buses fill machine inputs for the night; the last comes after every item's late cycle callback, so import buses
    /// collect what was produced overnight and export buses top up the slots marked since the first window. Slots
    /// marked during the rest of the night stay marked and run on the first frame of the morning.
    /// </summary>
    internal void OnNightWindow(int window)
    {
        if (_running || SaveManager.IsDecoding || window is not (FirstNightWindow or LastNightWindow)) return;
        _recheckLost = false;
        Resolver.Invalidate();
        _running = true;
        try
        {
            // Only a completed full pass may retire count wakes that existed at window entry.
            var countWakeCutoff = _dirty.CountWakeVersion;
            MaintainConfigs();
            var parts = _parts.Values.ToArray();
            foreach (var part in parts.Where(part => part.IsGone)) Detach(part.Bus);
            var live = parts.Where(part => !part.IsGone).ToArray();
            var exports = live.Where(part => part.Kind == IOBusKind.Export).OrderBy(part => part.Bus.GetUniqueID()).ToArray();
            if (window == FirstNightWindow)
            {
                foreach (var part in exports)
                {
                    _runningPart = part;
                    part.RunNight(NightPass.Full, Array.Empty<int>(), countWakeCutoff: countWakeCutoff);
                }

                return;
            }

            foreach (var part in live.Where(part => part.Kind == IOBusKind.Import))
            {
                _runningPart = part;
                part.RunNight(NightPass.Full, Array.Empty<int>());
                _dirty.Remove(part);
            }

            foreach (var part in exports)
            {
                _runningPart = part;
                var dirty = _dirty.Take(part, out var countSources);
                if (dirty.Count > 0) part.RunNight(NightPass.DirtyOnly, dirty, countSources);
            }
        }
        finally
        {
            FinishWork();
        }
    }

    internal void ConsumeNightCountWakes(IOBusPart part, IEnumerable<int> coveredSlots, long throughVersion) =>
        _dirty.RemoveCountWakes(part, coveredSlots, throughVersion);

    internal OverflowOutcome RouteOverflow(GameInventory? source, GameItem? item)
    {
        if (_disposed || _running || SaveManager.IsDecoding || source == null || item == null ||
            MapUIManager.Instance != null && MapUIManager.Instance.IsOutside ||
            item.parentInventory != null || !DetachedOverflowRoot.IsLive(item) ||
            !_parts.Values.Any(part => part.Kind == IOBusKind.Import))
            return OverflowOutcome.PendingFallback;

        _running = true;
        DetachedOverflowRoot? root = null;
        try
        {
            root = new DetachedOverflowRoot(item, DetachedOverflowRoot.ReadIdentity);
            var outcome = ImportBusOverflowRouter.Route(_parts.Values.OfType<ImportBusPart>().Where(part => part.IsPlaced),
                part => part.Bus.GetUniqueID(),
                part => part.ReadConfig().Config.Slots.Select(slot => slot.Ordinal),
                (part, ordinal) => part.OfferOverflow(source, root, ordinal));
            if (outcome == OverflowOutcome.PendingFallback) outcome = root.Observe();
            ReportOverflow(root, outcome);
            return outcome;
        }
        catch (Exception error)
        {
            if (root == null)
            {
                Transfers.Warning("bus_overflow_failed", $"Could not read the overflow remainder ({error.GetType().Name}).");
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

    private void ReportOverflow(DetachedOverflowRoot root, OverflowOutcome outcome)
    {
        if (outcome == OverflowOutcome.StoppedUnsafe)
            Transfers.Error("bus_overflow_unsafe", "Import bus overflow changed the remainder or its ownership. Native fallback was stopped.");
        if (root.Error is { } error)
            Transfers.Warning("bus_overflow_failed", $"Import bus overflow ended with {outcome} ({error.GetType().Name}).");
    }

    private void FinishWork()
    {
        _running = false;
        _runningPart = null;
        Flush();
    }

    private void OnInventoryPoliciesChanged()
    {
        _recheckSourceTargets = true;
    }

    private void OnModulesChanged(GameInventory inventory)
    {
        if (SaveManager.IsDecoding || Find(inventory.GetParentItem()) is not { } part) return;
        part.OnLayoutChanged();
        MarkAll(part.Bus);
        _changed.Add(part.Bus);
        Flush();
    }

    private void OnStored(NativeGridSnapshot snapshot, Grid grid)
    {
        if (_disposed || SaveManager.IsDecoding) return;
        // Queue only: an in-flight import can wake exports without running them inside the store or overflow call.
        foreach (var part in PartsIn(snapshot, grid))
            if (part is ExportBusPart export) export.OnStockAdded();
    }

    private void OnItemTagsChanged(ItemTagsChanged change)
    {
        // Identity reads and native transfers can call tag hooks while a slot is running. Do not feed them back.
        if (_disposed || SaveManager.IsDecoding) return;
        if (Find(change.Item) is { } part) QueueConfigMaintenance(part);
        if (!_running && change.Item.parentInventory is { } inventory) Subscriptions.MarkImports(inventory);
    }

    private void OnFluidContentsChanged(FluidContentsChanged change)
    {
        if (_disposed || _running || SaveManager.IsDecoding) return;
        Subscriptions.NotifyFluidChanged(change.Item);
    }

    // Queue only: a running bus wakes the others here, as when an export waits for what an import just delivered. The
    // running part records its own results afterwards and never wakes itself.
    private void OnFluidCellChanged(GameItem cell)
    {
        if (_disposed || SaveManager.IsDecoding || !FluidCellHandler.Instance.IsCell(cell)) return;
        foreach (var part in _parts.Values.ToArray())
            if (!ReferenceEquals(part, _runningPart)) part.OnNetworkChanged(BusSlotContent.Fluids);
    }

    private void RetryTransfers()
    {
        WakeAll(null);
        // Moving items does not bring back a missing target, so this recheck does not search the store again.
        if (!_disposed && !_running && !SaveManager.IsDecoding) _recheckLost = true;
    }

    private void OnNetworkChanged() => WakeAll(BusSlotContent.Items);

    private void WakeAll(BusSlotContent? content)
    {
        if (_running || SaveManager.IsDecoding) return;
        foreach (var part in _parts.Values.ToArray()) part.OnNetworkChanged(content);
    }

    // Export can free disk room. Imports use the store notification from the mounted component instead.
    private void WakeOtherKind(IOBusPart moved)
    {
        NativeGridSnapshot snapshot;
        Grid grid;
        try
        {
            snapshot = _scanner.Capture(moved.Bus);
            grid = snapshot.FindGrid(moved.Bus);
        }
        catch (Exception error)
        {
            Transfers.Warning("bus_run_failed", $"Could not find the bus network ({error.GetType().Name}).");
            return;
        }

        foreach (var part in PartsIn(snapshot, grid))
            if (part.Kind != moved.Kind) part.OnNetworkChanged(BusSlotContent.Items);
    }

    private IEnumerable<IOBusPart> PartsIn(NativeGridSnapshot snapshot, Grid grid)
    {
        foreach (var node in grid.Nodes)
            if (Find(snapshot.FindMachine(node)) is { } part) yield return part;
    }

    private void QueueRecoverableLostTargets()
    {
        foreach (var part in _parts.Values.ToArray()) part.QueueRecoverableLostTargets();
    }

    private void Flush()
    {
        if (_changed.Count == 0) return;
        var buses = _changed.ToArray();
        _changed.Clear();
        foreach (var bus in buses) Changed?.Invoke(bus);
    }

    /// <summary>Holds the storage subscriptions so they can be removed again.</summary>
    private sealed class StorageEvents : IDisposable
    {
        private readonly StorageService _storage;
        private readonly Action _handler;
        private readonly Action<NativeGridSnapshot, Grid> _stored;
        private readonly Action _sourcesChanged;

        internal StorageEvents(StorageService storage, Action handler, Action<NativeGridSnapshot, Grid> stored, Action sourcesChanged)
        {
            (_storage, _handler, _stored, _sourcesChanged) = (storage, handler, stored, sourcesChanged);
            _storage.InventoryPolicies.Changed += _sourcesChanged;
            _storage.Extracted += _handler;
            _storage.Stored += _stored;
        }

        public void Dispose()
        {
            _storage.InventoryPolicies.Changed -= _sourcesChanged;
            _storage.Extracted -= _handler;
            _storage.Stored -= _stored;
        }
    }
}
