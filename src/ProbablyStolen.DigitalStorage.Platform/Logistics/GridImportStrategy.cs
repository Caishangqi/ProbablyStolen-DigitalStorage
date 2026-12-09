using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Integration;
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
        BusFilter filter, int limit, Func<bool> links)
    {
        try
        {
            var storage = _power.Storage;
            var sources = storage.InventoryPolicies;
            var run = sources.Run;
            bool LinkInCurrentRun() => sources.Run == run && links() && sources.Run == run;
            var roots = grid.childItems.Where(item => item != null && ReferenceEquals(item.parentInventory, grid)).Distinct().ToList();
            var admission = storage.CheckStoreAdmission(bus, roots);
            var candidates = new List<BusCandidate<GameItem>>(roots.Count);
            var matches = new Dictionary<GameItem, (InventoryPolicies.Match Match, ItemKey Key)>();
            var refusals = new Dictionary<GameItem, string?>();
            for (var index = 0; index < roots.Count; index++)
            {
                var root = roots[index];
                if (!ReferenceEquals(root.parentInventory, grid)) continue;
                var match = sources.Inspect(root, automated: true);
                if (match.Claimed && !sources.IsCurrent(match))
                    return (new BusRunResult(0, root.unitCount, "terminal_storage_source_failed"), false);
                var type = root.identifier ?? string.Empty;
                var key = StorageService.ImportIdentity(root, grid, match);
                if (key == null || !filter.Admits(key)) continue;

                var refusal = admission[index] ?? (match.Transfer switch
                {
                    InventoryTransferMode.Refused => "bus_refuse_locked",
                    InventoryTransferMode.Singles => BusItemExtractionGuard.SourceRefusal(root),
                    _ => BusItemExtractionGuard.Refusal(root)
                });
                int? splitLimit = null;
                int? shared = null;
                if (match.Claimed)
                {
                    try { shared = match.Ledger?.GetImportStock(grid, type); }
                    catch (Exception error)
                    {
                        sources.Fault(match, "inventory_source_stock_failed", error);
                        return (new BusRunResult(0, root.unitCount, "terminal_storage_source_failed"), false);
                    }
                    if (refusal == null && match.Transfer == InventoryTransferMode.Singles)
                    {
                        splitLimit = Math.Max(0, root.MaxNumRemove());
                        if (splitLimit == 0) refusal = "bus_refuse_locked";
                    }
                }

                matches.Add(root, (match, key));
                refusals.Add(root, refusal);
                candidates.Add(new BusCandidate<GameItem>(root, root.GetUniqueID(), type, key, root.unitCount, splitLimit, shared));
            }

            var plan = ImportBusTransferPlanner.PlanQuantities(candidates, filter, slot.Keep, root => refusals[root]);
            if (plan.Candidates.Count == 0) return (new BusRunResult(0, plan.RefusedUnits, plan.FirstRefusalKey), false);

            var batch = new List<GameItem>();
            var requests = new Dictionary<GameItem, StorageService.ImportRequest>();
            var units = 0L;
            var budget = limit;
            var more = false;
            foreach (var (root, planned) in plan.Candidates)
            {
                if (budget == 0)
                {
                    more = true;
                    break;
                }
                var (match, key) = matches[root];
                var split = match.Transfer == InventoryTransferMode.Singles;
                var amount = split ? Math.Min(planned, budget) : planned;
                budget -= split ? amount : 1;
                more |= amount < planned;
                batch.Add(root);
                requests.Add(root, new StorageService.ImportRequest(amount, match, grid, key, LinkInCurrentRun));
                units += amount;
            }

            TerminalInsertionResult result;
            using (_scope.Enter(IOBusKind.Import))
                result = storage.Store(bus, batch, new TransferOperation(++_operations, "import_bus", units),
                    imports: requests, keep: slot.Keep);
            var moved = (int)Math.Min(int.MaxValue, Math.Max(0, result.StoredAmount));
            var stuck = (int)Math.Min(int.MaxValue, plan.RefusedUnits + Math.Max(0, units - moved));
            var reason = moved < units ? result.MessageKey : plan.FirstRefusalKey;
            if (moved > 0) RetryTransfers();
            _transfers.Verbose("bus_run", $"Import bus slot {slot.Ordinal} stored {moved} of {units} units ({result.Status}).");
            return (new BusRunResult(moved, stuck, reason), moved > 0 && more && result.Status != TerminalInsertionStatus.Failed);
        }
        catch (Exception error)
        {
            // A fault in native or other mod code must not stop the other slots. Storage commits per item and recovers
            // on failure, so anything not confirmed stays in the target grid; items confirmed before the fault did move.
            _transfers.Error("bus_run_failed", $"Import bus slot {slot.Ordinal} run failed ({error.GetType().Name}).");
            RetryTransfers();
            return (new BusRunResult(0, 0, "bus_run_failed"), false);
        }
    }

    internal OverflowOutcome StoreOverflow(GameItem bus, DetachedOverflowRoot root)
    {
        OverflowOutcome outcome;
        using (_scope.Enter(IOBusKind.Import)) outcome = _power.Storage.StoreOverflow(bus, root);
        if (outcome == OverflowOutcome.Stored)
        {
            try { RetryTransfers(); }
            catch (Exception error) { root.Record(error); }
            return root.Observe();
        }
        return outcome;
    }

    private void RetryTransfers()
    {
        _resolver.Invalidate();
        _events.PostTransferRetry();
    }
}
