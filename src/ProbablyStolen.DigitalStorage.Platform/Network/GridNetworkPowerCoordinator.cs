using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Network;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Application.Queries;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Pathing;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

internal sealed class GridNetworkPowerCoordinator
{
    private readonly NativeNetworkScanner _scanner;
    private readonly StorageService _storage;
    private readonly Func<long> _bufferCapacity;
    private readonly Action<string> _energyLog;
    private readonly NativeNetworkEvents _events;
    private readonly ControllerCacheRefill _refill;
    private readonly Dictionary<int, Statistics> _statistics = new();
    private readonly Dictionary<GameItem, long> _settled = new();
    private readonly SlotChargeSignals _charges = new();
    private readonly ControllerDrawnPower _drawnPower;
    private readonly ControllerUpdates _updates;
    private readonly Dictionary<GameItem, long> _converterSupplied = new();

    internal GridNetworkPowerCoordinator(NativeNetworkScanner scanner, Action<string> nativeLog,
        CellDiagnostics diagnostics, Func<int> controllerDraw, Func<long> bufferCapacity, Action<string> energyLog, NativeNetworkEvents events,
        Action<Action> schedule, InventoryPolicies? inventoryPolicies = null, StoredItemEvents? storedItems = null)
    {
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _bufferCapacity = bufferCapacity ?? throw new ArgumentNullException(nameof(bufferCapacity));
        _energyLog = energyLog ?? throw new ArgumentNullException(nameof(energyLog));
        _storage = new StorageService(scanner, IsPowered, nativeLog, diagnostics, inventoryPolicies, storedItems);
        _drawnPower = new ControllerDrawnPower(controllerDraw);
        _refill = new ControllerCacheRefill(schedule, _bufferCapacity, ReadRefillEnergy, RecordRefill, _events, _energyLog);
        _updates = new ControllerUpdates(_events, schedule, UpdateControllers);
    }

    /// <summary>Gets the storage operations shared by terminals and the public API.</summary>
    internal StorageService Storage => _storage;

    internal StorageService.SupplierStorage BeginTerminalRead(GameItem terminal) => _storage.BeginTerminalRead(terminal);

    internal IReadOnlyList<CellBayReference> ListCellBays(GameItem terminal) => _storage.ListCellBays(terminal);

    /// <summary>Mounts the network of a bus for one export run.</summary>
    internal StorageService.ExportSession BeginExport(GameItem bus, TransferOperation operation) =>
        _storage.BeginExport(bus, operation);

    internal TerminalInsertionResult StoreSelected(GameItem terminal, IReadOnlyList<GameItem> items,
        TransferOperation operation) => _storage.Store(terminal, items, operation);

    internal TerminalInsertionResult StoreSingle(GameItem terminal, GameItem item, int amount,
        TransferOperation? operation = null) => _storage.Store(terminal, new[] { item }, operation, amount);

    internal string?[] StoreRefusals(GameItem terminal, IReadOnlyList<GameItem> items, int? amount, bool checkCapacity) =>
        _storage.StoreRefusals(terminal, items, amount, checkCapacity);

    internal TerminalExtractionResult ExtractPiecesToPlayer(GameItem terminal, ItemKey key, long pieces,
        ExtractionPreference preference, TransferOperation operation) =>
        _storage.ExtractPieces(terminal, key, pieces, preference, operation);

    internal TerminalExtractionResult ExtractBatch(GameItem terminal, TerminalDragBatch batch,
        InventoryDropTarget target, TransferOperation operation) => _storage.ExtractBatchTo(terminal, batch, target, operation);

    /// <summary>Reads the energy of a network as it stands now.</summary>
    internal EnergyService GetEnergyService(NativeGridSnapshot snapshot, Grid grid)
    {
        var controller = OnlineController(snapshot, grid);
        return EnergyService.Create(grid, node => new NativeEnergyBalance(snapshot.FindMachine(node), _refill.IsBalanceBlocked),
            _bufferCapacity(),
            controller == null ? null : NativeControllerSlot.Battery(controller),
            controller == null ? null : FallbackOf(controller),
            controller == null ? null : NativeControllerSlot.Infinite(controller),
            controller == null ? default : StatisticsOf(controller).Snapshot);
    }

    internal static GameItem? OnlineController(NativeGridSnapshot snapshot, Grid grid) =>
        grid.GetPathingService().GetControllerState() == ControllerState.Online ? snapshot.FindController(grid) : null;

    internal GridTransferEnergyPort CreateTransferEnergyPort(GameItem machine) => new(() =>
    {
        if (!NativeNetworkScanner.IsNetworkMachine(machine)) return null;
        var snapshot = _scanner.Capture(machine);
        var grid = snapshot.FindGrid(machine);
        var controller = OnlineController(snapshot, grid);
        var energy = GetEnergyService(snapshot, grid);
        return (energy, controller == null ? null : () => QueueAfterEnergyChange(controller, energy.IsNetworkPowered));
    }, _events.PostEnergyChanged);

    /// <summary>Reads the energy of the network a machine belongs to.</summary>
    internal EnergyService GetEnergyService(GameItem machine)
    {
        var snapshot = _scanner.Capture(machine);
        return GetEnergyService(snapshot, snapshot.FindGrid(machine));
    }

    private EnergyService? ReadRefillEnergy(GameItem controller) => _scanner.CapturePlacedEnergy(controller) is { } snapshot
        ? GetEnergyService(snapshot, snapshot.FindGrid(controller)) : null;

    /// <summary>Scans the network a machine belongs to and reads its energy and machines.</summary>
    internal NetworkReading ReadNetwork(GameItem machine)
    {
        var snapshot = _scanner.Capture(machine);
        var grid = snapshot.FindGrid(machine);
        var samples = new Dictionary<string, GameItem>(StringComparer.Ordinal);
        foreach (var node in grid.Nodes)
        {
            var member = snapshot.FindMachine(node);
            if (!samples.ContainsKey(member.identifier)) samples[member.identifier] = member;
        }

        return Read(snapshot, grid, samples);
    }

    /// <summary>
    /// Reads the energy again over an earlier scan. Only valid while the network's machines are unchanged; a machine
    /// joining or leaving posts a network change, after which the network is scanned again.
    /// </summary>
    internal NetworkReading ReadEnergy(NetworkReading previous) => Read(previous.Snapshot, previous.Grid, previous.Samples);

    private NetworkReading Read(NativeGridSnapshot snapshot, Grid grid, IReadOnlyDictionary<string, GameItem> samples)
    {
        var energy = GetEnergyService(snapshot, grid);
        var machines = new List<(string, string, long)>(grid.Nodes.Count);
        foreach (var node in grid.Nodes)
        {
            var member = snapshot.FindMachine(node);
            machines.Add((member.identifier, member.GetDisplayName(), node.PowerUsage));
        }

        var state = GridNetworkStatusPresenter.Resolve(grid.GetPathingService().GetControllerState(), energy.IsNetworkPowered());
        var status = new NetworkStatus(machines, state, energy.IsAvailable ? (long)energy.GetStoredPower() : null,
            (long)energy.GetMaxStoredPower(), (long)energy.GetIdlePowerUsage());
        return new NetworkReading(snapshot, grid, samples, status);
    }

    internal void ReportCommittedEnergy(GameItem? controller, bool wasPowered, bool powered, bool increased)
    {
        if (controller != null) QueueAfterEnergyChange(controller, () => powered);
        _events.PostEnergyChanged(wasPowered, powered, increased);
    }

    private void QueueAfterEnergyChange(GameItem controller, Func<bool> readPowered)
    {
        _charges.Remember(controller, readPowered);
        _refill.Queue(controller);
    }

    private void OnCacheFilled(GameItem controller, long stored, bool wasPowered)
    {
        StatisticsOf(controller).Injected += stored;
        _events.PostEnergyChanged(wasPowered, GetEnergyService(controller).IsNetworkPowered(), increased: true);
    }

    private void RecordRefill(GameItem controller, long injected, bool powered)
    {
        if (injected > 0) StatisticsOf(controller).Injected += injected;
        _charges.Remember(controller, () => powered);
    }

    internal void TrackMachine(GameItem machine) => _scanner.TrackMachine(machine);

    /// <summary>
    /// Reports wireless connections that appeared or broke since the last call. A container can carry a bridge or
    /// controller away without a signal from it, so this runs every frame.
    /// </summary>
    internal void UpdateLinks()
    {
        if (!SaveManager.IsDecoding && _scanner.TakeLinkChange()) _events.Post(NetworkChangeReason.LinkChanged);
    }

    internal void RefreshPlacement(GameItem machine) => _scanner.RefreshPlacement(machine);

    internal void OnBatteryAttached(GameItem controller)
    {
        if (NativeControllerSlot.Item(controller) is { } source && NativeControllerSlot.IsConverter(source))
            _refill.Queue(controller);
        else
            Funnel(controller);
    }

    internal void QueueRefill(GameItem controller) => _refill.Queue(controller);

    internal void CancelRefill(GameItem controller) => _refill.Cancel(controller);

    internal void ResumeRefills() => _refill.Resume();

    internal void EndRun()
    {
        _refill.Reset();
        _scanner.ResetPlacements();
        _statistics.Clear();
        _charges.Clear();
        _settled.Clear();
        _drawnPower.Forget();
        _updates.Reset();
        _converterSupplied.Clear();
    }

    internal void CloseRefills()
    {
        _updates.Dispose();
        _refill.Close();
    }

    private void UpdateControllers()
    {
        foreach (var controller in PlacedControllers())
        {
            _drawnPower.Declare(controller);
            if (NativeControllerSlot.Infinite(controller) != null) Funnel(controller);
        }
    }

    private static IEnumerable<GameItem> PlacedControllers() => SaveManager.IsDecoding || !PlayerStore.HasInstance
        ? Array.Empty<GameItem>()
        : StoredScans.Placed(PlayerStore.Instance).Where(item => item.identifier == ControllerItem.ItemId);

    internal bool IsPowered(NativeGridSnapshot snapshot, Grid grid) => GetEnergyService(snapshot, grid).IsNetworkPowered();

    /// <summary>
    /// Refills the controller buffer from the slot battery, or tops it up from a receiver or Hypertech battery. The game
    /// sends no notice when a battery is charged or a receiver's source changes, so this runs when a battery is put in,
    /// after loading, when the window opens and before each night.
    /// </summary>
    /// <returns>The amount pulled from a receiver or Hypertech battery; energy moved from the battery is already counted.</returns>
    internal long Funnel(GameItem controller)
    {
        if (SaveManager.IsDecoding || !NativeNetworkScanner.CanAccessGrid(controller)) return 0;
        if (NativeControllerSlot.Item(controller) is not { } item || NativeControllerSlot.IsConverter(item))
        {
            ForgetCharge(controller);
            return 0;
        }

        try
        {
            var energy = GetEnergyService(controller);
            energy.Refill();
            if (NativeControllerSlot.FunnelSource(controller) is not { } source) return 0;
            var wasPowered = energy.IsNetworkPowered();
            var stored = energy.Funnel(source);
            if (stored > 0) OnCacheFilled(controller, stored, wasPowered);

            return stored;
        }
        catch (EnergyLedgerException)
        {
            _energyLog("Energy taken from the controller slot could not be stored or returned.");
            return 0;
        }
        finally
        {
            RememberCharge(controller);
        }
    }

    /// <summary>
    /// Reacts to a controller battery whose charge something else changed: the stored energy changed, and a network that
    /// came back online or dropped offline tells terminals, buses and IO Ports to read it again. A charging battery
    /// reports about once per second; a refresh without a charge change is ignored.
    /// </summary>
    internal void OnSlotChargeChanged(GameItem controller)
    {
        if (!NativeNetworkScanner.CanAccessGrid(controller) || NativeControllerSlot.ChargeOf(controller) is not { } charge) return;
        var change = _charges.Observe(controller.GetUniqueID(), charge, () => GetEnergyService(controller).IsNetworkPowered(),
            out var restoredStorage);
        if (change == SlotChargeChange.Unchanged) return;
        _refill.Queue(controller);
        _events.PostEnergyChanged();
        if (change != SlotChargeChange.Changed)
            _events.Post(change == SlotChargeChange.Restored ? NetworkChangeReason.PowerRestored : NetworkChangeReason.PowerLost);
        else if (restoredStorage) _events.PostTransferRetry();
    }

    /// <summary>Forgets what charge signals saw once the slot no longer holds the battery.</summary>
    internal void ForgetCharge(GameItem controller) => _charges.Forget(controller.uniqueId);

    // After the mod moved energy itself, the next signal compares against what the network holds now.
    private void RememberCharge(GameItem controller) =>
        _charges.Remember(controller, () => GetEnergyService(controller).IsNetworkPowered());

    /// <summary>Declares the draw of controllers restored by the game's load callbacks and feeds their slot sources.</summary>
    internal void OnGameLoaded()
    {
        foreach (var controller in PlacedControllers())
        {
            _drawnPower.Declare(controller);
            Funnel(controller);
        }
    }

    /// <summary>Settles the night's standby draw once per night pass of the store.</summary>
    internal EnergySettlement? OnControllerCycleEnd(GameItem controller)
    {
        if (!NativeNetworkScanner.CanAccessGrid(controller)) return null;
        if (SaveManager.IsDecoding) return null;
        if (EnergyCycleHooks.Installed)
        {
            if (!EnergyCycleHooks.InNight) return null;
            if (_settled.TryGetValue(controller, out var cycle) && cycle == EnergyCycleHooks.Cycle) return null;
            _settled[controller] = EnergyCycleHooks.Cycle;
        }

        try
        {
            Funnel(controller);
            var energy = GetEnergyService(controller);
            var wasPowered = energy.IsNetworkPowered();
            var result = energy.SettleCycle();
            if (result.Status == EnergySettlementStatus.Paid)
            {
                var statistics = StatisticsOf(controller);
                statistics.LastPaid = result.Demand;
                statistics.Injected = 0;
                if (result.FromStorage > 0)
                    ReportCommittedEnergy(controller, wasPowered, energy.IsNetworkPowered(), increased: false);
                else
                    _events.PostEnergyChanged();
            }

            return result;
        }
        catch (EnergyLedgerException)
        {
            _energyLog("The night's network draw was paid by the slot item but the stored energy changed.");
            return null;
        }
        // The game runs every item's cycle callback in one loop; a failure here must not stop the others.
        catch (Exception error)
        {
            _energyLog($"The night's network draw could not be settled ({error.GetType().Name}).");
            return null;
        }
    }

    /// <summary>
    /// Lets the game price a Current Converter in a controller slot. The game prices converter service from the host's
    /// <c>machinery_drawn_power</c> when the store closes and again when the end-of-day screen opens, and charges the last
    /// price in the night pass. So each pricing writes the part of the standby draw the stored energy does not cover, or
    /// nothing for a network that cannot be supplied, and controllers that no longer need a price declare their own draw.
    /// </summary>
    internal void OnServicePricing()
    {
        if (SaveManager.IsDecoding || !PlayerStore.HasInstance) return;
        var priced = new HashSet<GameItem>();
        foreach (var controller in PlacedControllers())
        {
            if (NativeControllerSlot.Item(controller) is not { } item || !NativeControllerSlot.IsConverter(item)) continue;
            var energy = GetEnergyService(controller);
            var shortfall = energy.IsControllerOnline && energy.IsAvailable
                ? (long)Math.Max(0, energy.GetIdlePowerUsage() - energy.GetStoredPower()) : 0;
            _drawnPower.Bill(controller, shortfall > int.MaxValue ? 0 : (int)shortfall);
            priced.Add(controller);
        }

        _drawnPower.ReleaseExcept(priced, ReportHookFailure);
    }

    internal void BeginNight()
    {
        _settled.Clear();
        _converterSupplied.Clear();
    }

    internal void EndNight()
    {
        _converterSupplied.Clear();
        _drawnPower.ReleaseAll(ReportHookFailure);
        _refill.Resume();
    }

    // The night pass can supply at most what the game priced. Daytime purchases go through the cache refill.
    private IFallbackSupplyPort? FallbackOf(GameItem controller)
    {
        var fallback = NativeControllerSlot.Fallback(controller);
        if (fallback == null || !EnergyCycleHooks.InNight || NativeControllerSlot.Item(controller) is not { } item ||
            !NativeControllerSlot.IsConverter(item)) return fallback;
        return new PricedFallbackSupply(fallback,
            () => _drawnPower.Billed(controller) - Supplied(controller),
            amount => _converterSupplied[controller] = Supplied(controller) + amount);
    }

    private long Supplied(GameItem controller) => _converterSupplied.TryGetValue(controller, out var amount) ? amount : 0;

    internal void ReportHookFailure(Exception error) =>
        _energyLog($"An energy pricing or night step failed ({error.GetType().Name}).");

    private Statistics StatisticsOf(GameItem controller)
    {
        var id = controller.GetUniqueID();
        if (!_statistics.TryGetValue(id, out var statistics)) _statistics[id] = statistics = new Statistics();
        return statistics;
    }

    private sealed class Statistics
    {
        internal long LastPaid { get; set; }

        internal long Injected { get; set; }

        internal EnergyStatistics Snapshot => new(LastPaid, Injected);
    }
}

/// <summary>One read of a network: the scan it was taken from, one machine of each kind, and the figures shown.</summary>
internal sealed class NetworkReading
{
    internal NetworkReading(NativeGridSnapshot snapshot, Grid grid, IReadOnlyDictionary<string, GameItem> samples,
        NetworkStatus status)
    {
        Snapshot = snapshot;
        Grid = grid;
        Samples = samples;
        Status = status;
    }

    internal NativeGridSnapshot Snapshot { get; }

    internal Grid Grid { get; }

    internal IReadOnlyDictionary<string, GameItem> Samples { get; }

    internal NetworkStatus Status { get; }
}
