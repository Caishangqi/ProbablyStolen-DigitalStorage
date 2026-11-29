using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Network;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>What the bus window shows for one bus.</summary>
internal sealed class ImportBusDisplay
{
    internal ImportBusDisplay(ImportBusReadResult read, int moduleCount, string networkKey,
        IReadOnlyDictionary<int, BusTargetStatus> targets, IReadOnlyDictionary<int, ImportBusRunResult> results)
    {
        Read = read;
        ModuleCount = moduleCount;
        NetworkKey = networkKey;
        Targets = targets;
        Results = results;
    }

    internal ImportBusReadResult Read { get; }
    internal int ModuleCount { get; }
    internal string NetworkKey { get; }
    internal IReadOnlyDictionary<int, BusTargetStatus> Targets { get; }
    internal IReadOnlyDictionary<int, ImportBusRunResult> Results { get; }
}

/// <summary>Reads what the bus window shows, without moving anything.</summary>
internal sealed class ImportBusDisplayReader
{
    private readonly ImportBusCoordinator _coordinator;
    private readonly GridNetworkPowerCoordinator _power;
    private readonly NativeNetworkScanner _scanner;

    internal ImportBusDisplayReader(ImportBusCoordinator coordinator, GridNetworkPowerCoordinator power, NativeNetworkScanner scanner)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
    }

    internal ImportBusDisplay Read(GameItem bus) =>
        new(ImportBusNativeState.Read(bus), ImportBusItem.ModuleCount(bus), NetworkKey(bus), _coordinator.Targets(bus),
            _coordinator.Results(bus));

    private string NetworkKey(GameItem bus)
    {
        try
        {
            var snapshot = _scanner.Capture(bus);
            var grid = snapshot.FindGrid(bus);
            return GridNetworkStatusPresenter.Resolve(grid.GetPathingService().GetControllerState(),
                _power.IsPowered(snapshot, grid)) switch
            {
                GridNetworkDisplayStatus.Online => "network_status_online",
                GridNetworkDisplayStatus.Unpowered => "network_status_unpowered",
                GridNetworkDisplayStatus.ControllerConflict => "network_status_controller_conflict",
                _ => "network_status_no_controller"
            };
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            return "network_status_no_controller";
        }
    }
}
