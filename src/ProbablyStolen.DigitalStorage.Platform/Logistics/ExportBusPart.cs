using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// An export bus: each slot sends the network items its whitelist names into its target grid. A run spends at most one
/// batch of root items over all its slots, visiting slots and list entries in the bus's scheduling order. A slot runs
/// again when its target loses items or, if it was waiting for items, when the network's contents change.
/// </summary>
internal sealed class ExportBusPart : IOBusPart
{
    /// <summary>The most root items one daytime run sends, matching the native hopper batch.</summary>
    internal const int BatchSize = 64;

    private readonly GridExportStrategy _strategy;
    private readonly BusScheduleCursor _cursor = new();
    private readonly Random _random = new();

    internal ExportBusPart(GameItem bus, BusTickManagerService service, BusConfigCache configs, GridExportStrategy strategy)
        : base(bus, IOBusDefinition.Export, service, configs) =>
        _strategy = strategy ?? throw new ArgumentNullException(nameof(strategy));

    /// <summary>
    /// Gets the callbacks of items leaving the target or part of a stack being taken, which is how machines use up
    /// their inputs.
    /// </summary>
    internal override BusWatchEvents WatchEvents => BusWatchEvents.RemoveEnd | BusWatchEvents.ChangeAmount;

    /// <inheritdoc />
    internal override BusWorkOutcome DoBusWork(IReadOnlyList<int> slots, Func<bool> hasTime)
    {
        var run = Run(slots, BatchSize);
        return new BusWorkOutcome(run?.DidWork == true, run?.BudgetSpent == true ? slots : Array.Empty<int>());
    }

    /// <inheritdoc />
    internal override bool RunNight(NightPass pass, IReadOnlyCollection<int> dirtySlots)
    {
        IReadOnlyList<int> slots;
        if (pass == NightPass.Full)
        {
            var read = ReadConfig();
            if (read.State != BusConfigState.Readable) return false;
            slots = read.Config.Slots.Select(slot => slot.Ordinal).ToArray();
        }
        else slots = dirtySlots.ToArray();

        // Each run sends at least one root or reports no work, so the loop ends.
        var moved = false;
        while (Run(slots, BatchSize) is { DidWork: true }) moved = true;
        return moved;
    }

    /// <summary>Wakes the slots that were waiting for the network to have their items.</summary>
    internal override void OnNetworkChanged() => WakeWaitingSlots(stockAdded: false);

    /// <summary>New stock may contain a key that fits, even after a different key ran out of room.</summary>
    internal void OnStockAdded() => WakeWaitingSlots(stockAdded: true);

    private void WakeWaitingSlots(bool stockAdded)
    {
        foreach (var (ordinal, result) in LatestResults)
            if (result.Wait == BusWait.Items || (stockAdded && result.Wait == BusWait.Room)) Service.MarkDirty(this, ordinal);
    }

    /// <summary>A different number of slots invalidates the round-robin position.</summary>
    internal override void OnLayoutChanged() => _cursor.Reset();

    private ExportBusRun? Run(IReadOnlyList<int> ordinals, int budget)
    {
        var read = ReadConfig();
        if (read.State != BusConfigState.Readable) return null;
        var inputs = new List<ExportSlotInput>();
        var targets = new Dictionary<int, GameInventory>();
        foreach (var ordinal in ordinals.Distinct().OrderBy(ordinal => ordinal))
        {
            if (!read.Config.TryGet(ordinal, out var config)) continue;
            var filter = Configs.Filter(Bus, config);
            // A slot without a whitelist sends nothing, so it neither resolves nor watches its target.
            if (filter.IsEmpty)
            {
                Service.Subscriptions.Release(Bus, ordinal);
                continue;
            }

            if (!TryResolveSlot(ordinal, out var slot, out var grid)) continue;
            inputs.Add(new ExportSlotInput(ordinal, filter, slot.Keep, CanonicalAttributeSource.Instance));
            targets[ordinal] = grid;
        }

        if (inputs.Count == 0) return null;
        var run = _strategy.Run(Bus, inputs, targets, read.Config.Scheduling, _cursor, _random, budget);
        foreach (var (ordinal, result) in run.Results) Record(ordinal, result);
        return run;
    }
}
