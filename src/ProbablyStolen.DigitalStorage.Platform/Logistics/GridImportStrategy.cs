using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Stores the items one bus slot moves from its resolved target grid. Whole root items go through the same path as
/// the terminal, so an item leaves its grid only when storage confirms it.
/// </summary>
internal sealed class GridImportStrategy
{
    private readonly GridNetworkPowerCoordinator _power;
    private readonly BusTargetResolver _resolver;
    private readonly NativeNetworkEvents _events;
    private readonly CategoryLog _transfers;
    private readonly BusTransferScope _scope;
    private long _operations;

    internal GridImportStrategy(GridNetworkPowerCoordinator power, BusTargetResolver resolver, NativeNetworkEvents events,
        CategoryLog transfers, BusTransferScope scope)
    {
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    /// <summary>
    /// Stores up to <paramref name="limit"/> planned items. <c>More</c> is true when the batch was full and stored
    /// something, so more items may be waiting.
    /// </summary>
    internal (BusRunResult Result, bool More) Run(GameItem bus, GameInventory grid, BusSlotConfig slot,
        BusFilter filter, int limit)
    {
        try
        {
            var roots = grid.childItems.Where(item => item != null).ToList();
            var candidates = new List<BusCandidate<GameItem>>(roots.Count);
            foreach (var root in roots)
                candidates.Add(new BusCandidate<GameItem>(root, root.GetUniqueID(), root.identifier ?? string.Empty,
                    StorageService.Identify(root), root.unitCount));

            var plan = ImportBusTransferPlanner.Plan(candidates, filter, slot.Keep, Refusal);
            if (plan.Candidates.Count == 0) return (new BusRunResult(0, plan.RefusedUnits, plan.FirstRefusalKey), false);

            var batch = plan.Candidates.Take(limit).ToList();
            var units = batch.Sum(item => item.unitCount);
            TerminalInsertionResult result;
            using (_scope.Enter(IOBusKind.Import))
                result = _power.StoreSelected(bus, batch, new TransferOperation(++_operations, "import_bus", units));
            var moved = (int)Math.Min(int.MaxValue, Math.Max(0, result.StoredAmount));
            var stuck = plan.RefusedUnits + Math.Max(0, units - moved);
            var reason = moved < units ? result.MessageKey : plan.FirstRefusalKey;
            if (moved > 0) ContentsChanged();
            _transfers.Verbose("bus_run", $"Import bus slot {slot.Ordinal} stored {moved} of {units} units ({result.Status}).");
            return (new BusRunResult(moved, stuck, reason), moved > 0 && plan.Candidates.Count > batch.Count);
        }
        catch (Exception error)
        {
            // A fault in native or other mod code must not stop the other slots. Storage commits per item and recovers
            // on failure, so anything not confirmed stays in the target grid; items confirmed before the fault did move.
            _transfers.Error("bus_run_failed", $"Import bus slot {slot.Ordinal} run failed ({error.GetType().Name}).");
            ContentsChanged();
            return (new BusRunResult(0, 0, "bus_run_failed"), false);
        }
    }

    internal OverflowOutcome StoreOverflow(GameItem bus, DetachedOverflowRoot root)
    {
        OverflowOutcome outcome;
        using (_scope.Enter(IOBusKind.Import)) outcome = _power.Storage.StoreOverflow(bus, root);
        if (outcome == OverflowOutcome.Stored)
        {
            try { ContentsChanged(); }
            catch (Exception error) { root.Record(error); }
            return root.Observe();
        }
        return outcome;
    }

    private static string? Refusal(GameItem root) => BusItemExtractionGuard.Refusal(root);

    private void ContentsChanged()
    {
        _resolver.Invalidate();
        // Open terminals redraw on this signal; storing through the bus changes the network like a terminal store.
        _events.Post(NetworkChangeReason.ContentsChanged);
    }
}
