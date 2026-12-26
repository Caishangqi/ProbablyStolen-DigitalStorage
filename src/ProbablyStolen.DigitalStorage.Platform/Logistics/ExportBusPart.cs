using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// An export bus: each slot sends the items its whitelist names into its target grid, or the liquid its rules name into
/// a linked container. A run spends at most one batch over all its slots, visiting slots and rules in the bus's
/// scheduling order. A slot runs again when its target loses items or liquid or, if it was waiting for them, when the
/// network's contents change.
/// </summary>
internal sealed class ExportBusPart : IOBusPart
{
    internal const int DefaultDayBatchSize = 8;
    internal const int MinimumDayBatchSize = 1;
    internal const int MaximumDayBatchSize = 64;
    private const int NightBatchSize = 64;

    private readonly GridExportStrategy _strategy;
    private readonly IFluidBusStrategy _fluids;
    private readonly BusScheduleCursor _cursor = new();
    private readonly BusScheduleCursor _fluidCursor = new();
    private readonly Random _random = new();
    private readonly ExportRefusals _refusals = new();

    internal ExportBusPart(GameItem bus, BusTickManagerService service, BusConfigCache configs, GridExportStrategy strategy,
        IFluidBusStrategy fluids)
        : base(bus, IOBusDefinition.Export, service, configs)
    {
        _strategy = strategy ?? throw new ArgumentNullException(nameof(strategy));
        _fluids = fluids ?? throw new ArgumentNullException(nameof(fluids));
    }

    /// <summary>
    /// Gets the callbacks of items leaving the target or part of a stack being taken, which is how machines use up
    /// their inputs.
    /// </summary>
    internal override BusWatchEvents WatchEvents => BusWatchEvents.RemoveEnd | BusWatchEvents.ChangeAmount;

    /// <inheritdoc />
    internal override BusWorkOutcome DoBusWork(IReadOnlyList<int> slots, Func<bool> hasTime,
        IReadOnlyDictionary<int, BusCountWake>? countSources = null)
    {
        var faulted = new HashSet<int>();
        var run = Run(slots, Service.GetExportBusDayBatchSize(), countSources, faulted);
        return new BusWorkOutcome(run?.DidWork == true,
            run?.HasMore == true ? slots.Where(slot => !faulted.Contains(slot)).ToArray() : Array.Empty<int>());
    }

    /// <inheritdoc />
    internal override bool RunNight(NightPass pass, IReadOnlyCollection<int> dirtySlots,
        IReadOnlyDictionary<int, BusCountWake>? countSources = null, long? countWakeCutoff = null)
    {
        IReadOnlyList<int> slots;
        if (pass == NightPass.Full)
        {
            if (!TryReadWorkConfig(out var config, out _)) return false;
            slots = config.Slots.Select(slot => slot.Ordinal).ToArray();
            _refusals.Clear();
        }
        else slots = dirtySlots.ToArray();

        // Each run sends at least one root or reports no work, so the loop ends.
        var moved = false;
        var faulted = new HashSet<int>();
        while (Run(slots, NightBatchSize, countSources, faulted) is { } run)
        {
            if (!run.DidWork)
            {
                if (pass == NightPass.Full && countWakeCutoff is { } cutoff)
                    Service.ConsumeNightCountWakes(this, run.Results.Where(entry => entry.Value.Wait != BusWait.Fault).Select(entry => entry.Key), cutoff);
                break;
            }
            moved = true;
        }
        return moved;
    }

    /// <summary>Wakes the slots that were waiting for the network to have their items.</summary>
    internal override void OnNetworkChanged(BusSlotContent? content) => WakeWaitingSlots(content, stockAdded: false);

    /// <summary>New stock may contain a key that fits, even after a different key ran out of room.</summary>
    internal void OnStockAdded() => WakeWaitingSlots(BusSlotContent.Items, stockAdded: true);

    private void WakeWaitingSlots(BusSlotContent? content, bool stockAdded)
    {
        foreach (var (ordinal, result) in LatestResults(content))
            if (result.Wait == BusWait.Items || (stockAdded && result.Wait == BusWait.Room)) Service.MarkDirty(this, ordinal);
    }

    /// <inheritdoc />
    internal override void OnFullRunQueued() => _refusals.Clear();

    /// <summary>A different number of slots invalidates the round-robin position.</summary>
    internal override void OnLayoutChanged()
    {
        base.OnLayoutChanged();
        _cursor.Reset();
        _fluidCursor.Reset();
    }

    // A fluid move that could not be confirmed must not repeat on its own, so its slot joins faulted and is left out of
    // the following runs of the same frame or night window.
    private ExportBusRun? Run(IReadOnlyList<int> ordinals, int budget,
        IReadOnlyDictionary<int, BusCountWake>? countSources, ISet<int> faulted)
    {
        if (!TryReadWorkConfig(out var config, out var tags)) return null;
        var inputs = new List<ExportSlotInput>();
        var policies = QuantityPolicies;
        var targets = new Dictionary<int, GameInventory>();
        var fluids = new List<FluidExportTarget>();
        var fluidSlots = new Dictionary<int, (BusSlotConfig Slot, GameItem Container)>();
        foreach (var ordinal in ordinals.Distinct().OrderBy(ordinal => ordinal))
        {
            if (!config.TryGet(ordinal, out var stored) || faulted.Contains(ordinal)) continue;
            if (stored.Content == BusSlotContent.Fluids)
            {
                var rules = new BusFluidFilter(Kind, stored);
                if (!TryResolveSlot(ordinal, out var fluidSlot, out var target, watchTarget: !rules.IsEmpty) || rules.IsEmpty) continue;
                if (Service.Resolver.FindContainer(fluidSlot.Target!.Value, target) is not { } container)
                {
                    Record(ordinal, BusRunResult.Nothing, BusSlotContent.Fluids);
                    continue;
                }

                fluids.Add(new FluidExportTarget(ordinal, rules, container));
                fluidSlots.Add(ordinal, (fluidSlot, container));
                continue;
            }

            var filter = Configs.Filter(Bus, stored);
            if (!TryResolveSlot(ordinal, out var slot, out var grid, watchTarget: !filter.IsEmpty,
                    countSource: countSources?.GetValueOrDefault(ordinal).Grid) || filter.IsEmpty) continue;
            inputs.Add(new ExportSlotInput(ordinal, filter, CanonicalAttributeSource.Instance, policies));
            targets[ordinal] = grid;
        }

        bool ConfigIsCurrent() => RunConfigIsCurrent(tags);

        if (!ConfigIsCurrent() || inputs.Count == 0 && fluids.Count == 0) return null;
        var results = new Dictionary<int, BusRunResult>();
        var didWork = false;
        var hasMore = false;
        if (inputs.Count > 0)
        {
            var run = _strategy.Run(Bus, inputs, targets, config.Scheduling, _cursor, _random, Latch, _refusals, budget, ConfigIsCurrent);
            didWork = run.DidWork;
            hasMore = run.HasMore;
            foreach (var (ordinal, result) in run.Results)
            {
                results[ordinal] = result;
                if (ConfigIsCurrent()) Record(ordinal, result);
            }
        }

        if (fluids.Count > 0 && ConfigIsCurrent())
        {
            using var running = Service.Scope.Enter(Kind);
            var run = _fluids.Export(Bus, fluids, policies, config.Scheduling, _fluidCursor, _random, Latch,
                ordinal => ConfigIsCurrent() && LinksContainer(fluidSlots[ordinal].Slot, fluidSlots[ordinal].Container));
            didWork |= run.DidWork;
            hasMore |= run.HasMore;
            foreach (var (ordinal, result) in run.Results)
            {
                results[ordinal] = result;
                if (result.Wait == BusWait.Fault) faulted.Add(ordinal);
                if (ConfigIsCurrent()) Record(ordinal, result, BusSlotContent.Fluids);
            }
        }

        return new ExportBusRun(results, didWork, hasMore && ConfigIsCurrent());
    }
}
