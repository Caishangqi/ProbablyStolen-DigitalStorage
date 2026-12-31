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

    private readonly HashSet<int> _fluidResults = new();
    private readonly HashSet<(BusTags Snapshot, BusTagWrite Result)> _reportedRecovery = new();
    private BusTags? _failedRecovery;
    private BusTags? _activeTags;
    private bool _configRegistered;
    private bool _interrupted;

    /// <summary>The localization key of a slot paused because saved parts of it cannot be read.</summary>
    internal const string PausedReason = "bus_slot_paused_unreadable";

    private const BusWatchEvents FluidWatchEvents = BusWatchEvents.Add | BusWatchEvents.RemoveEnd | BusWatchEvents.Fluids;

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
    internal BusReadResult ReadConfig() => ReadConfig(out _);

    internal BusReadResult ReadConfig(out BusTags tags)
    {
        var read = Configs.Read(Bus, out tags);
        if ((_activeTags is { } active && !active.Equals(tags)) ||
            (read.State == BusConfigState.RecoveryNeeded && !RecoverySaveFailed(tags)))
            Service.QueueConfigMaintenance(this);
        return read;
    }

    internal bool TryReadWorkConfig(out BusConfig config, out BusTags tags)
    {
        var read = ReadConfig(out tags);
        config = read.Config;
        _activeTags ??= tags;
        if (!_activeTags.Value.Equals(tags))
        {
            // The caller may have taken dirty slots out of the queue before reading the config.
            _interrupted = true;
            Service.QueueConfigMaintenance(this);
            return false;
        }

        if (read.State != BusConfigState.Readable || _interrupted) return false;
        OnConfigRead(config);
        return true;
    }

    internal void NoteConfigRegistered() => _configRegistered = true;

    protected virtual void OnConfigRead(BusConfig config)
    {
    }

    internal bool RecoverySaveFailed(BusTags tags) => _failedRecovery is { } failed && failed.Equals(tags);

    internal void RetryConfigRecovery()
    {
        if (ReadConfig(out var tags).State == BusConfigState.RecoveryNeeded && RecoverySaveFailed(tags))
        {
            _failedRecovery = null;
            Service.QueueConfigMaintenance(this);
            Service.NotifyChanged(Bus);
        }
    }

    internal void MaintainConfig()
    {
        if (IsGone)
        {
            Service.Detach(Bus);
            return;
        }

        var read = Configs.Read(Bus, out var snapshot);
        var recover = read.State == BusConfigState.RecoveryNeeded && !RecoverySaveFailed(snapshot);
        if (!recover && !_interrupted && _activeTags is { } active && active.Equals(snapshot) &&
            (_configRegistered || read.State != BusConfigState.Readable)) return;

        ResetConfigWork(snapshot, resetLayout: read.State == BusConfigState.RecoveryNeeded);
        if (recover)
        {
            var result = BusNativeState.TryRecover(Bus, Configs.Format, snapshot);
            if (result == BusTagWrite.Failed) _failedRecovery = snapshot;
            if ((result is BusTagWrite.Saved or BusTagWrite.Failed) && _reportedRecovery.Add((snapshot, result)))
            {
                // GetUniqueID can allocate an ID, so only read the existing field here.
                var instance = Bus.uniqueId == 0 ? "unassigned" : Bus.uniqueId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var detail = $"{LogName} instance {instance} ({read.Failure}).";
                if (result == BusTagWrite.Saved) Service.Transfers.Warning("bus_config_recovered", "Saved empty settings for " + detail);
                else Service.Transfers.Error("bus_config_recovery_failed", "Could not write or verify empty settings for " + detail);
            }
        }

        // After the CAS, apply any newer valid config. A different bad snapshot queues another pass.
        Configs.Read(Bus, out var latest);
        _activeTags = latest;
        Service.MarkAll(Bus);
    }

    /// <summary>Saves a configuration and runs its slots; refused when the stored tags cannot be read.</summary>
    internal bool Save(BusTags expected, BusConfig config)
    {
        if (!BusNativeState.TryWrite(Bus, Configs.Format, expected, config)) return false;
        ReadConfig(out var written);
        if (_activeTags is not { } active || !active.Equals(written)) ResetConfigWork(written, resetLayout: false);
        else Latch.Clear();
        Service.MarkAll(Bus);
        return true;
    }

    internal bool HasTags(BusTags expected) => BusNativeState.ReadTags(Bus, Configs.Format).Equals(expected);

    protected bool RunConfigIsCurrent(BusTags expected)
    {
        if (!_interrupted && HasTags(expected)) return true;
        // Even if the tags change back before maintenance, the interrupted run dropped its continuation.
        _interrupted = true;
        Service.QueueConfigMaintenance(this);
        return false;
    }

    /// <summary>Gets the target callbacks that make a slot of this bus run again.</summary>
    internal abstract BusWatchEvents WatchEvents { get; }

    /// <summary>Runs the given dirty slots while <paramref name="hasTime"/> allows.</summary>
    internal abstract BusWorkOutcome DoBusWork(IReadOnlyList<int> slots, Func<bool> hasTime,
        IReadOnlyDictionary<int, BusCountWake>? countSources = null);

    /// <summary>Runs the bus inside a native night window and reports whether any units moved.</summary>
    internal abstract bool RunNight(NightPass pass, IReadOnlyCollection<int> dirtySlots,
        IReadOnlyDictionary<int, BusCountWake>? countSources = null, long? countWakeCutoff = null);

    /// <summary>
    /// Called after the network's items (<see cref="BusSlotContent.Items"/>) or liquid changed, or both when
    /// <paramref name="content"/> is null, outside this bus's own moves.
    /// </summary>
    internal abstract void OnNetworkChanged(BusSlotContent? content);

    /// <summary>Called when every slot is due to run, as after a settings change or opening the window.</summary>
    internal virtual void OnFullRunQueued()
    {
    }

    /// <summary>Called after the installed slot expansion modules changed.</summary>
    internal virtual void OnLayoutChanged() => Latch.Clear();

    /// <summary>Marks lost targets that can resolve again.</summary>
    internal void QueueRecoverableLostTargets()
    {
        if (_targets.Count == 0 || !IsPlaced) return;
        if (!TryReadWorkConfig(out var config, out _)) return;
        var limit = AvailableSlots;
        foreach (var (ordinal, status) in _targets)
        {
            if (status != BusTargetStatus.Lost || ordinal >= limit) continue;
            if (_losses.TryGetValue(ordinal, out var loss) && loss == BusTargetLoss.SessionExpired) continue;
            if (!config.TryGet(ordinal, out var slot) || slot.Target is not { } key) continue;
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
    protected bool TryResolveSlot(int ordinal, out BusSlotConfig slot, out GameInventory grid,
        bool watchTarget = true, GameInventory? countSource = null)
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
        if (!TryReadWorkConfig(out var config, out _) || !config.TryGet(ordinal, out var found) || found.Target is not { } key ||
            !found.Enabled || ordinal >= AvailableSlots)
        {
            Service.Subscriptions.Release(Bus, ordinal);
            return false;
        }

        if (found.Fault != BusSlotFault.None)
        {
            Service.Subscriptions.Release(Bus, ordinal);
            Record(ordinal, new BusRunResult(0, 0, PausedReason, BusWait.Fault), found.Content);
            return false;
        }

        var container = Service.Resolver.FindContainerItem(key);
        // Watched even while the target is lost: putting the container down again is what brings the slot back.
        if (container != null && watchTarget) Service.Subscriptions.EnsureContainer(container, Bus, ordinal);
        if (!Service.Resolver.TryResolve(key, Kind, out var resolved, out var loss) || resolved == null)
        {
            if (key.Kind != BusTargetKind.Container) Service.Subscriptions.Release(Bus, ordinal);
            SetLoss(ordinal, loss);
            if (SetTarget(ordinal, BusTargetStatus.Lost))
                Service.Transfers.Info("bus_target_lost", $"{LogName} slot {ordinal} target lost ({loss}).");
            return false;
        }

        SetLoss(ordinal, BusTargetLoss.None);
        SetTarget(ordinal, BusTargetStatus.Connected);
        if (watchTarget)
        {
            if (container == null)
            {
                var fluids = found.Content == BusSlotContent.Fluids;
                Service.Subscriptions.Ensure(resolved, Bus, ordinal, fluids ? FluidWatchEvents : WatchEvents, Kind);
                if (Kind == IOBusKind.Import)
                    Service.Subscriptions.EnsureContents(Bus, ordinal,
                        fluids ? Array.Empty<GameInventory>() : Service.Resolver.ContainerGridsIn(resolved), WatchEvents, Kind);
            }
        }
        else Service.Subscriptions.Release(Bus, ordinal);
        if (countSource != null && !ReferenceEquals(resolved, countSource)) return false;

        slot = found;
        grid = resolved;
        return true;
    }

    /// <summary>Gets whether a slot's saved link still leads to the same grid and container.</summary>
    protected bool LinksContainer(BusSlotConfig slot, GameItem container) => IsUnlocked(slot.Ordinal) && slot.Target is { } key &&
        Service.Resolver.TryResolve(key, Kind, out var grid, out _) && grid != null &&
        ReferenceEquals(Service.Resolver.FindContainer(key, grid), container);

    /// <summary>Records the latest result of a slot; an unchanged result does not redraw the window.</summary>
    protected void Record(int ordinal, BusRunResult result, BusSlotContent content = BusSlotContent.Items)
    {
        if (content == BusSlotContent.Fluids) _fluidResults.Add(ordinal);
        else _fluidResults.Remove(ordinal);
        if (_results.TryGetValue(ordinal, out var previous) && previous.Equals(result)) return;
        _results[ordinal] = result;
        Service.NotifyChanged(Bus);
    }

    /// <summary>Gets the latest results about one content, or all, for parts that wake slots by what they wait for.</summary>
    protected IEnumerable<KeyValuePair<int, BusRunResult>> LatestResults(BusSlotContent? content) => content == null
        ? _results : _results.Where(entry => _fluidResults.Contains(entry.Key) == (content == BusSlotContent.Fluids));

    private void ResetConfigWork(BusTags tags, bool resetLayout)
    {
        Release();
        _results.Clear();
        _fluidResults.Clear();
        _targets.Clear();
        _losses.Clear();
        if (resetLayout) OnLayoutChanged();
        else Latch.Clear();
        Service.ClearConfigWork(this);
        Service.NotifyChanged(Bus);
        _activeTags = tags;
        _configRegistered = false;
        _interrupted = false;
    }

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
