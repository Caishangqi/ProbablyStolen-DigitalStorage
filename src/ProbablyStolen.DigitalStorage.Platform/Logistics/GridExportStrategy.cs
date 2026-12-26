using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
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
    private readonly NativeNetworkEvents _events;
    private readonly CategoryLog _transfers;
    private readonly BusTransferScope _scope;
    private long _operations;

    internal GridExportStrategy(GridNetworkPowerCoordinator power, NativeNetworkEvents events,
        CategoryLog transfers, BusTransferScope scope)
    {
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    /// <summary>Runs the slots of one export bus whose targets resolved.</summary>
    internal ExportBusRun Run(GameItem bus, IReadOnlyList<ExportSlotInput> slots, IReadOnlyDictionary<int, GameInventory> targets,
        BusSchedulingMode mode, BusScheduleCursor cursor, Random random, RestockLatch latch, ExportRefusals refusals, int budget,
        Func<bool> configIsCurrent)
    {
        var context = new BusTransferContext(budget);
        var profile = _transfers.IsEnabled(LogVerbosity.Verbose);
        var started = profile ? Stopwatch.GetTimestamp() : 0;
        var operation = new TransferOperation(++_operations, "export_bus", budget);
        long mountTicks = 0, stockTicks = 0, workTicks = 0, moveTicks = 0, movedUnits = 0;
        var movedRoots = 0;
        var moves = profile ? new ExportMoveProfile() : null;
        var outcome = "failed";
        var phase = "mount";
        try
        {
            using var running = _scope.Enter(IOBusKind.Export);
            ExportBusRun run;
            using (var session = _power.BeginExport(bus, operation))
            {
                if (profile) mountTicks = Stopwatch.GetTimestamp() - started;
                if (!session.Online)
                {
                    outcome = "offline";
                    return Offline(slots);
                }

                phase = "stock";
                var stock = new ExportStock(session.ReadStock());
                var workStarted = profile ? Stopwatch.GetTimestamp() : 0;
                if (profile) stockTicks = workStarted - started - mountTicks;
                phase = "work";
                var targetsView = new ExternalStorageFacade(_power.Storage.InventoryPolicies, _transfers);
                run = ExportBusWork.Run(slots, mode, cursor, random, context, stock, latch,
                    (ordinal, itemId) => targetsView.UnitsOf(targets[ordinal], itemId), Export);
                if (profile) workTicks = Stopwatch.GetTimestamp() - workStarted;
                phase = "finish";

                ExportStep Export(int ordinal, ItemKey key, int pieces, long units)
                {
                    if (!profile) return session.Export(key, targets[ordinal], pieces, units, configIsCurrent, refusals);
                    var moveStarted = Stopwatch.GetTimestamp();
                    try
                    {
                        var step = session.Export(key, targets[ordinal], pieces, units, configIsCurrent, refusals, moves);
                        movedRoots += step.Pieces;
                        movedUnits += step.Units;
                        return step;
                    }
                    finally
                    {
                        moveTicks += Stopwatch.GetTimestamp() - moveStarted;
                    }
                }
            }

            if (run.DidWork) RetryTransfers();
            if (profile) outcome = run.Results.Values.Any(result => result.Wait == BusWait.Fault) ? "failed" : "complete";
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
        finally
        {
            if (moves != null)
            {
                var elapsedTicks = Stopwatch.GetTimestamp() - started;
                double Milliseconds(long ticks) => ticks * (1000d / Stopwatch.Frequency);
                var result = $"op={operation.Id} outcome={outcome} phase={phase} slots={slots.Count} root_budget={budget} moved_roots={movedRoots} moved_units={movedUnits}";
                var setup = FormattableString.Invariant($"total_ms={Milliseconds(elapsedTicks):F3} mount_ms={Milliseconds(mountTicks):F3} stock_ms={Milliseconds(stockTicks):F3}");
                var work = FormattableString.Invariant($"work_ms={Milliseconds(workTicks):F3} move_ms={Milliseconds(moveTicks):F3}");
                var steps = FormattableString.Invariant($"expel_ms={Milliseconds(moves.ExpelTicks):F3} search_ms={Milliseconds(moves.SearchTicks):F3} accept_ms={Milliseconds(moves.AcceptTicks):F3} return_ms={Milliseconds(moves.ReturnTicks):F3} skipped_roots={moves.Skipped}");
                _transfers.Verbose("bus_export_perf", $"{result} {setup} {work} {steps}");
            }
        }
    }

    private static ExportBusRun Offline(IReadOnlyList<ExportSlotInput> slots) =>
        new(slots.ToDictionary(slot => slot.Ordinal, _ => new BusRunResult(0, 0, "terminal_storage_unavailable", BusWait.Items)), false, false);

    private void RetryTransfers() => _events.PostTransferRetry();
}
