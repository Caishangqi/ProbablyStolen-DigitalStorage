using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>How much of a bus a night window runs.</summary>
internal enum NightPass
{
    /// <summary>Every usable slot, until it has nothing more to move.</summary>
    Full,

    /// <summary>Only the slots marked since the previous window.</summary>
    DirtyOnly,
}

/// <summary>What one call of <see cref="IOBusPart.DoBusWork"/> leaves for later frames.</summary>
internal readonly struct BusWorkOutcome
{
    internal BusWorkOutcome(bool didWork, IReadOnlyList<int> again)
    {
        DidWork = didWork;
        Again = again ?? throw new ArgumentNullException(nameof(again));
    }

    /// <summary>Gets whether any slot moved something.</summary>
    internal bool DidWork { get; }

    /// <summary>Gets the slots to run on a later frame: slots the budget did not reach and slots with more waiting.</summary>
    internal IReadOnlyList<int> Again { get; }
}

/// <summary>
/// The runtime state of one placed bus: its last results, target states and loss reasons. The configuration itself
/// stays in the bus's tags and is read through the shared cache on every use, so dropping or recreating a part never
/// changes what is saved.
/// </summary>
internal abstract class IOBusPart
{
    private readonly Dictionary<int, BusRunResult> _results = new();
    private readonly Dictionary<int, BusTargetStatus> _targets = new();
    private readonly Dictionary<int, BusTargetLoss> _losses = new();

    protected IOBusPart(GameItem bus, IOBusDefinition definition, BusTickManagerService service, BusConfigCache configs)
    {
        Bus = bus ?? throw new ArgumentNullException(nameof(bus));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Service = service ?? throw new ArgumentNullException(nameof(service));
        Configs = configs ?? throw new ArgumentNullException(nameof(configs));
        if (configs.Kind != definition.Kind) throw new ArgumentException("The configuration cache reads another kind of bus.", nameof(configs));
    }

    /// <summary>Gets the bus item.</summary>
    internal GameItem Bus { get; }

    protected RestockLatch Latch { get; } = new();

    /// <summary>Gets the quantity limits used for this bus's transfers.</summary>
    protected IBusQuantityPolicySource QuantityPolicies => Service.QuantityPoliciesOf(Bus);

    /// <summary>Gets the bus definition.</summary>
    internal IOBusDefinition Definition { get; }

    /// <summary>Gets which way the bus moves items.</summary>
    internal IOBusKind Kind => Definition.Kind;

    /// <summary>Gets how log lines name this kind of bus.</summary>
    protected string LogName => Kind == IOBusKind.Import ? "Import bus" : "Export bus";

    protected BusTickManagerService Service { get; }

    protected BusConfigCache Configs { get; }

    /// <summary>Gets how many slots the installed slot expansion modules give.</summary>
    internal int AvailableSlots => Service.Layout.StageFor(BusModuleFactory.SlotExpansionCount(Bus)).SlotCount;

    /// <summary>Gets whether the bus no longer exists, as after it was destroyed or sold.</summary>
    internal bool IsGone => Bus.unitCount <= 0 || Bus is GameItemElement element && element.IsDestroyed();

    /// <summary>Gets whether the bus stands in an owned grid and can move items.</summary>
    internal bool IsPlaced => NativeNetworkScanner.CanAccessGrid(Bus) && Bus.parentInventory is GameGridInventory parent &&
        parent.childItems.Any(candidate => ReferenceEquals(candidate, Bus)) && GeneralHelper.IsItemOwned(Bus);

    /// <summary>Gets whether a slot is inside the current stage of a placed bus.</summary>
    internal bool IsUnlocked(int ordinal) => IsPlaced && ordinal < AvailableSlots;

    /// <summary>Gets the latest target state of each slot that ran since loading.</summary>
    internal IReadOnlyDictionary<int, BusTargetStatus> Targets => new Dictionary<int, BusTargetStatus>(_targets);

    /// <summary>Gets the latest run result of each slot that ran since loading.</summary>
    internal IReadOnlyDictionary<int, BusRunResult> Results => new Dictionary<int, BusRunResult>(_results);

    /// <summary>Gets the filter of one slot of the current configuration.</summary>
    internal BusFilter FilterOf(BusSlotConfig slot) => Configs.Filter(Bus, slot);

    /// <summary>Reads the configuration, decoding it only when the tags changed.</summary>
    internal BusReadResult ReadConfig() => Configs.Read(Bus);

    internal BusReadResult ReadConfig(out BusTags tags) => Configs.Read(Bus, out tags);

    /// <summary>Saves a configuration and runs its slots; refused when the stored tags cannot be read.</summary>
    internal bool Save(BusTags expected, BusConfig config)
    {
        if (!BusNativeState.TryWrite(Bus, Configs.Format, expected, config)) return false;
        // A slot may now point at another target or hold other rules, so no refill carries over.
        Latch.Clear();
        // Slots that lost their link stop watching their old grid now; linked ones are watched again when they run.
        foreach (var slot in Enumerable.Range(0, Service.Layout.Stages[Service.Layout.MaxStage].SlotCount))
            if (!config.TryGet(slot, out var stored) || stored.Target == null)
            {
                Service.Subscriptions.Release(Bus, slot);
                _targets.Remove(slot);
                _losses.Remove(slot);
            }
        Service.MarkAll(Bus);
        return true;
    }

    /// <summary>Saves quantity nodes for new rule IDs before publishing the base configuration that uses them.</summary>
    internal bool SaveCopy(BusTags expected, BusConfig config, AdvancedLogisticsConfigStore quantities,
        IReadOnlyList<(string Source, string Copy)> copies)
    {
        if (!BusNativeState.ReadTags(Bus, Configs.Format).Equals(expected)) return false;
        if (quantities.Read(Bus).Config is not { } stored) return false;
        var next = stored.CopyRules(copies);
        if (next.Equals(stored)) return Save(expected, config);
        if (!quantities.TryCommit(Bus, next)) return false;
        if (Save(expected, config)) return true;

        // New IDs are inert while the base tags are unchanged. If the base write is uncertain, keep their limits.
        if (BusNativeState.ReadTags(Bus, Configs.Format).Equals(expected) && next.Equals(quantities.Read(Bus).Config) &&
            !quantities.TryCommit(Bus, stored))
            Service.Transfers.Warning("bus_quantity_copy_rollback_failed", "Could not remove quantity nodes from an unsuccessful bus copy.");
        return false;
    }

    /// <summary>Gets the target callbacks that make a slot of this bus run again.</summary>
    internal abstract BusWatchEvents WatchEvents { get; }

    /// <summary>Runs the given dirty slots while <paramref name="hasTime"/> allows.</summary>
    internal abstract BusWorkOutcome DoBusWork(IReadOnlyList<int> slots, Func<bool> hasTime);

    /// <summary>Runs the bus inside a native night window and reports whether any units moved.</summary>
    internal abstract bool RunNight(NightPass pass, IReadOnlyCollection<int> dirtySlots);

    /// <summary>Called after the network's contents changed outside this bus's own moves.</summary>
    internal virtual void OnNetworkChanged()
    {
    }

    /// <summary>Called after the installed slot expansion modules changed.</summary>
    internal virtual void OnLayoutChanged() => Latch.Clear();

    /// <summary>Marks lost targets that can resolve again.</summary>
    internal void QueueRecoverableLostTargets()
    {
        if (!IsPlaced) return;
        var read = ReadConfig();
        if (read.State != BusConfigState.Readable) return;
        var limit = AvailableSlots;
        foreach (var (ordinal, status) in _targets)
        {
            if (status != BusTargetStatus.Lost || ordinal >= limit) continue;
            if (_losses.TryGetValue(ordinal, out var loss) && loss == BusTargetLoss.SessionExpired) continue;
            if (!read.Config.TryGet(ordinal, out var slot) || slot.Target is not { } key) continue;
            if (Service.Resolver.CanResolve(key, Kind)) Service.MarkDirty(this, ordinal);
        }
    }

    /// <summary>Stops watching every target of the bus.</summary>
    internal void Release() => Service.Subscriptions.ReleaseBus(Bus);

    /// <summary>Drops the decoded configuration kept for the bus.</summary>
    internal void Forget() => Configs.Forget(Bus);

    /// <summary>
    /// Reads a slot and resolves its target, recording the target state. Returns false if the bus or slot cannot run now.
    /// A slot that cannot transfer items does not subscribe to its target.
    /// </summary>
    protected bool TryResolveSlot(int ordinal, out BusSlotConfig slot, out GameInventory grid, bool watchTarget = true)
    {
        slot = null!;
        grid = null!;
        if (IsGone)
        {
            Service.Detach(Bus);
            return false;
        }

        if (!IsPlaced)
        {
            Service.Subscriptions.Release(Bus, ordinal);
            return false;
        }
        // The shop is not simulated while the player is away; the native hopper skips the same way.
        if (MapUIManager.Instance != null && MapUIManager.Instance.IsOutside) return false;
        var read = ReadConfig();
        if (read.State != BusConfigState.Readable || !read.Config.TryGet(ordinal, out var found) || found.Target is not { } key ||
            ordinal >= AvailableSlots)
        {
            Service.Subscriptions.Release(Bus, ordinal);
            return false;
        }

        if (!Service.Resolver.TryResolve(key, Kind, out var resolved, out var loss) || resolved == null)
        {
            Service.Subscriptions.Release(Bus, ordinal);
            SetLoss(ordinal, loss);
            if (SetTarget(ordinal, BusTargetStatus.Lost))
                Service.Transfers.Info("bus_target_lost", $"{LogName} slot {ordinal} target lost ({loss}).");
            return false;
        }

        SetLoss(ordinal, BusTargetLoss.None);
        SetTarget(ordinal, BusTargetStatus.Connected);
        if (watchTarget) Service.Subscriptions.Ensure(resolved, Bus, ordinal, WatchEvents, Kind);
        else Service.Subscriptions.Release(Bus, ordinal);
        slot = found;
        grid = resolved;
        return true;
    }

    /// <summary>Records the latest result of a slot; an unchanged result does not redraw the window.</summary>
    protected void Record(int ordinal, BusRunResult result)
    {
        if (_results.TryGetValue(ordinal, out var previous) && previous.Equals(result)) return;
        _results[ordinal] = result;
        Service.NotifyChanged(Bus);
    }

    /// <summary>Gets the latest results, for parts that wake slots by what they wait for.</summary>
    protected IEnumerable<KeyValuePair<int, BusRunResult>> LatestResults => _results;

    private void SetLoss(int ordinal, BusTargetLoss loss)
    {
        if (loss == BusTargetLoss.None) _losses.Remove(ordinal);
        else _losses[ordinal] = loss;
    }

    private bool SetTarget(int ordinal, BusTargetStatus status)
    {
        var changed = !_targets.TryGetValue(ordinal, out var previous) || previous != status;
        _targets[ordinal] = status;
        if (changed) Service.NotifyChanged(Bus);
        return changed;
    }
}
