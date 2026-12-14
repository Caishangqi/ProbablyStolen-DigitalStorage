using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Sends network items into the targets of an export bus. One run mounts the network once; each root leaves its page
/// only to go straight into the target, and anything the target does not take goes back to where it was, so a root is
/// counted as sent only when the target confirmed it.
/// </summary>
internal sealed class GridExportStrategy
{
    private readonly GridNetworkPowerCoordinator _power;
    private readonly BusTargetResolver _resolver;
    private readonly NativeNetworkEvents _events;
    private readonly CategoryLog _transfers;
    private readonly BusTransferScope _scope;
    private long _operations;

    internal GridExportStrategy(GridNetworkPowerCoordinator power, BusTargetResolver resolver, NativeNetworkEvents events,
        CategoryLog transfers, BusTransferScope scope)
    {
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    /// <summary>Runs the slots of one export bus whose targets resolved.</summary>
    internal ExportBusRun Run(GameItem bus, IReadOnlyList<ExportSlotInput> slots, IReadOnlyDictionary<int, GameInventory> targets,
        BusSchedulingMode mode, BusScheduleCursor cursor, Random random, RestockLatch latch, int budget, Func<bool> configIsCurrent)
    {
        var context = new BusTransferContext(budget);
        try
        {
            using var running = _scope.Enter(IOBusKind.Export);
            ExportBusRun run;
            using (var session = _power.BeginExport(bus, new TransferOperation(++_operations, "export_bus", budget)))
            {
                if (!session.Online) return Offline(slots);
                var stock = new ExportStock(session.ReadStock());
                var targetsView = new ExternalStorageFacade(_power.Storage.InventoryPolicies, _transfers);
                run = ExportBusWork.Run(slots, mode, cursor, random, context, stock, latch,
                    (ordinal, itemId) => targetsView.UnitsOf(targets[ordinal], itemId),
                    (ordinal, key, pieces, units) => session.Export(key, targets[ordinal], pieces, units, configIsCurrent));
            }

            if (run.DidWork) RetryTransfers();
            _transfers.Verbose("bus_run", $"Export bus sent {run.Results.Values.Sum(result => result.MovedUnits)} units.");
            return run;
        }
        catch (Exception error)
        {
            // A fault in native or other mod code must not stop the other buses. Every root that was not confirmed
            // went back to its page; roots confirmed before the fault did move.
            _transfers.Error("bus_run_failed", $"Export bus run failed ({error.GetType().Name}).");
            RetryTransfers();
            return new ExportBusRun(slots.ToDictionary(slot => slot.Ordinal,
                _ => new BusRunResult(0, 0, ExportBusWork.FailedReason, BusWait.Fault)), context.HasDoneWork, false);
        }
    }

    private static ExportBusRun Offline(IReadOnlyList<ExportSlotInput> slots) =>
        new(slots.ToDictionary(slot => slot.Ordinal, _ => new BusRunResult(0, 0, "terminal_storage_unavailable", BusWait.Items)), false, false);

    private void RetryTransfers()
    {
        _resolver.Invalidate();
        _events.PostTransferRetry();
    }
}
