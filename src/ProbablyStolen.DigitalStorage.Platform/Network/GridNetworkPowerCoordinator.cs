using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Queries;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Pathing;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

internal sealed class GridNetworkPowerCoordinator
{
    private readonly NativeNetworkScanner _scanner;
    private readonly EnergyService _energyService = new();
    private readonly StorageService _storage;

    internal GridNetworkPowerCoordinator(NativeNetworkScanner scanner, Action<string> nativeLog, Func<GameItem, bool> migrate,
        CellDiagnostics diagnostics, NativeInventorySources? inventorySources = null)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _storage = new StorageService(scanner, IsPowered, nativeLog, migrate, diagnostics, inventorySources);
    }

    /// <summary>Gets the storage operations shared by terminals and the public API.</summary>
    internal StorageService Storage => _storage;

    internal StorageService.SupplierStorage BeginTerminalRead(GameItem terminal) => _storage.BeginTerminalRead(terminal);

    internal IReadOnlyList<CellBayReference> ListCellBays(GameItem terminal) => _storage.ListCellBays(terminal);

    /// <summary>Mounts the network of a bus for one export run.</summary>
    internal StorageService.ExportSession BeginExport(GameItem bus, TransferOperation operation) =>
        _storage.BeginExport(bus, operation);

    internal TerminalInsertionResult StoreSelected(GameItem terminal, IReadOnlyList<GameItem> items,
        TransferOperation operation, bool useSources = true) => _storage.Store(terminal, items, operation, useSources: useSources);

    internal TerminalInsertionResult StoreSingle(GameItem terminal, GameItem item, int amount,
        TransferOperation? operation = null, bool useSources = true) =>
        _storage.Store(terminal, new[] { item }, operation, amount, useSources: useSources);

    internal string?[] StoreRefusals(GameItem terminal, IReadOnlyList<GameItem> items, int? amount, bool useSources = true) =>
        _storage.StoreRefusals(terminal, items, amount, useSources);

    internal TerminalExtractionResult ExtractPiecesToPlayer(GameItem terminal, ItemKey key, long pieces,
        ExtractionPriority priority, TransferOperation operation) =>
        _storage.ExtractPieces(terminal, key, pieces, priority, operation);

    internal TerminalExtractionResult ExtractBatch(GameItem terminal, TerminalDragBatch batch,
        InventoryDropTarget target, TransferOperation operation) => _storage.ExtractBatchTo(terminal, batch, target, operation);

    internal GridPowerResult OnControllerCycleEnd(GameItem controller)
    {
        var snapshot = _scanner.Capture(controller);
        var grid = snapshot.FindGrid(controller);
        if (grid.GetPathingService().GetControllerState() != ControllerState.Online)
        {
            return _energyService.OnTurnEnd(grid, null);
        }

        var source = new NativeEnergySource(snapshot.FindController(grid));
        return _energyService.OnTurnEnd(grid, source);
    }

    internal bool IsPowered(NativeGridSnapshot snapshot, Grid grid)
    {
        if (grid.GetPathingService().GetControllerState() != ControllerState.Online)
        {
            return false;
        }

        return _energyService.IsNetworkPowered(grid,
            new NativeEnergySource(snapshot.FindController(grid)));
    }
}
