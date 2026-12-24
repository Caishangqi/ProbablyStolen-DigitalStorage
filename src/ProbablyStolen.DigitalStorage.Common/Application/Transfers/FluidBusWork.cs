using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>What fluid bus moves need from the platform.</summary>
public interface IFluidBusMover
{
    /// <summary>Runs one request with a new request id against the scene.</summary>
    FluidTransferResult Execute(FluidTransferKind kind, FluidBucketTarget? target, long amount, FluidTransferScene scene);

    /// <summary>Gets whether the slot is still linked as it was when the run started.</summary>
    bool IsCurrent(int ordinal);

    /// <summary>Gets the localization key of why a request moved nothing.</summary>
    string? ReasonKey(FluidTransferOutcome outcome, FluidStoreReason reason);
}

/// <summary>One fluid slot of an export bus as a run sees it.</summary>
public sealed class FluidExportSlot
{
    /// <summary>Creates a slot input.</summary>
    public FluidExportSlot(int ordinal, BusFluidFilter filter, Func<FluidTransferScene> scene)
    {
        if (ordinal < 0) throw new ArgumentOutOfRangeException(nameof(ordinal));
        Ordinal = ordinal;
        Filter = filter ?? throw new ArgumentNullException(nameof(filter));
        OpenScene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    /// <summary>Gets the slot ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the slot's rules.</summary>
    public BusFluidFilter Filter { get; }

    /// <summary>
    /// Reads the network's cells with the slot's container. It runs when the slot's turn comes, so a cell that an earlier
    /// slot's move left protected is no longer offered.
    /// </summary>
    public Func<FluidTransferScene> OpenScene { get; }
}

/// <summary>
/// Moves liquid for bus slots. All amounts are microlitres. A rule's network volume is everything held by the buckets
/// whose contents match the rule, and its container volume is all liquid in the linked container. A move whose result is
/// not confirmed ends the slot's run with <see cref="BusWait.Fault"/>, so nothing repeats it on its own.
/// </summary>
public static class FluidBusWork
{
    /// <summary>The localization key of a slot whose container holds liquid its rule does not match.</summary>
    public const string MismatchReason = "bus_fluid_container_mismatch";

    /// <summary>The localization key of a slot whose container's filter keeps nothing of what it receives.</summary>
    public const string FilteredReason = "bus_fluid_filtered_out";

    /// <summary>The localization key of a slot whose move could not be confirmed.</summary>
    public const string UncertainReason = "bus_fluid_uncertain";

    /// <summary>The localization key of a slot without a powered network.</summary>
    public const string OfflineReason = "terminal_storage_unavailable";

    // One request fills one bucket; this bounds a run over many nearly full buckets.
    private const int MaximumRequests = 64;

    /// <summary>
    /// Pours the container of one import slot into the network. <c>More</c> is true when liquid was moved and some is left
    /// for another visit.
    /// </summary>
    public static (BusRunResult Result, bool More) Import(int ordinal, BusFluidFilter filter, IBusQuantityPolicySource policies,
        RestockLatch latch, FluidTransferScene scene, IFluidBusMover mover)
    {
        if (filter == null) throw new ArgumentNullException(nameof(filter));
        if (policies == null) throw new ArgumentNullException(nameof(policies));
        if (latch == null) throw new ArgumentNullException(nameof(latch));
        if (scene == null) throw new ArgumentNullException(nameof(scene));
        if (mover == null) throw new ArgumentNullException(nameof(mover));
        if (scene.Container is not { } container) return (BusRunResult.Nothing, false);
        var contents = container.Read();
        if (!filter.Admits(contents, out var rules)) return (BusRunResult.Nothing, false);
        if (!scene.Online) return (new BusRunResult(0, contents.Total, OfflineReason), false);

        var remaining = contents.Total;
        foreach (var rule in rules)
        {
            var policy = policies.PolicyOf(rule.RuleId);
            var plan = QuantityPlanner.Plan(policy, contents.Total, policy.ReadsTarget ? NetworkVolume(scene, rule) : 0,
                latch.IsRestocking(ordinal, rule.RuleId));
            latch.Set(ordinal, rule.RuleId, plan.Restocking);
            if (plan.Allowed <= 0)
                return (plan.Stop == QuantityStop.SourceFloor ? BusRunResult.Nothing : new BusRunResult(0, contents.Total, StopReason(plan.Stop)), false);
            remaining = Math.Min(remaining, plan.Allowed);
        }

        long moved = 0;
        for (var request = 0; request < MaximumRequests && remaining > 0 && mover.IsCurrent(ordinal); request++)
        {
            var result = mover.Execute(FluidTransferKind.Deposit, null, remaining, scene);
            if (result.Outcome == FluidTransferOutcome.Uncertain)
                return (new BusRunResult(moved, 0, UncertainReason, BusWait.Fault), false);
            if (result.Outcome != FluidTransferOutcome.Moved || result.Amount <= 0)
            {
                ReleaseFilled(ordinal, rules, policies, latch, scene);
                return (new BusRunResult(moved, container.Read().Total, mover.ReasonKey(result.Outcome, result.Reason)), false);
            }

            moved += result.Amount;
            remaining -= result.Amount;
        }

        ReleaseFilled(ordinal, rules, policies, latch, scene);
        return (new BusRunResult(moved, 0, null), moved > 0 && !container.Read().IsEmpty);
    }

    /// <summary>
    /// Fills the containers of export slots, visiting slots and rules in the bus's scheduling order.
    /// </summary>
    public static ExportBusRun Export(IReadOnlyList<FluidExportSlot> slots, IBusQuantityPolicySource policies, BusSchedulingMode mode,
        BusScheduleCursor cursor, Random random, RestockLatch latch, IFluidBusMover mover)
    {
        if (slots == null) throw new ArgumentNullException(nameof(slots));
        if (policies == null) throw new ArgumentNullException(nameof(policies));
        if (cursor == null) throw new ArgumentNullException(nameof(cursor));
        if (latch == null) throw new ArgumentNullException(nameof(latch));
        if (mover == null) throw new ArgumentNullException(nameof(mover));
        var results = new Dictionary<int, BusRunResult>();
        var lastWorked = -1;
        foreach (var index in BusScheduler.Order(mode, slots.Count, cursor.Slot, random))
        {
            var slot = slots[index];
            var visit = new SlotVisit(slot, policies, latch, mover);
            var lastRule = -1;
            foreach (var entry in BusScheduler.Order(mode, slot.Filter.Rules.Count, cursor.EntryOf(slot.Ordinal), random))
            {
                if (visit.Ended) break;
                if (visit.Fill(slot.Filter.Rules[entry]) > 0) lastRule = entry;
            }

            cursor.SetEntry(slot.Ordinal, BusScheduler.Advance(mode, lastRule < 0 ? cursor.EntryOf(slot.Ordinal) : lastRule, 1,
                slot.Filter.Rules.Count, lastRule >= 0));
            if (lastRule >= 0) lastWorked = index;
            results[slot.Ordinal] = visit.Result();
        }

        cursor.Slot = BusScheduler.Advance(mode, lastWorked < 0 ? cursor.Slot : lastWorked, 1, slots.Count, lastWorked >= 0);
        return new ExportBusRun(results, lastWorked >= 0, false);
    }

    private static long NetworkVolume(FluidTransferScene scene, BusFluidRule rule) => Matching(scene, rule).Sum(bucket => bucket.View.Contents.Total);

    private static IReadOnlyList<(int CellToken, FluidBucketView View)> Matching(FluidTransferScene scene, BusFluidRule rule)
    {
        var found = new List<(int, FluidBucketView)>();
        var views = new List<FluidBucketView>();
        foreach (var cell in scene.Cells)
        {
            views.Clear();
            cell.Storage.GetAvailableBuckets(views);
            found.AddRange(views.Where(view => rule.Accepts(view.Contents)).Select(view => (cell.CellToken, view)));
        }

        return found;
    }

    // The visit that reached the level ends the refill, even if the target drops again before the next visit.
    private static void ReleaseFilled(int ordinal, IEnumerable<BusFluidRule> rules, IBusQuantityPolicySource policies, RestockLatch latch,
        FluidTransferScene scene)
    {
        foreach (var rule in rules)
        {
            var policy = policies.PolicyOf(rule.RuleId);
            if (latch.IsRestocking(ordinal, rule.RuleId) && QuantityPlanner.IsFilled(policy, NetworkVolume(scene, rule)))
                latch.Set(ordinal, rule.RuleId, false);
        }
    }

    private static string? StopReason(QuantityStop stop) => stop switch
    {
        QuantityStop.Blocked => QuantityPlanner.BlockedReason,
        QuantityStop.TargetLevel => QuantityPlanner.TargetLevelReason,
        _ => null,
    };

    private sealed class SlotVisit
    {
        private readonly FluidExportSlot _slot;
        private FluidTransferScene? _scene;
        private readonly IBusQuantityPolicySource _policies;
        private readonly RestockLatch _latch;
        private readonly IFluidBusMover _mover;
        private long _moved;
        private string? _reason;
        private bool _waitsForLiquid;
        private bool _waitsForRoom;
        private bool _fault;

        internal SlotVisit(FluidExportSlot slot, IBusQuantityPolicySource policies, RestockLatch latch, IFluidBusMover mover) =>
            (_slot, _policies, _latch, _mover) = (slot, policies, latch, mover);

        internal bool Ended { get; private set; }

        internal long Fill(BusFluidRule rule)
        {
            var scene = _scene ??= _slot.OpenScene();
            if (!scene.Online)
            {
                _reason = OfflineReason;
                _waitsForLiquid = true;
                Ended = true;
                return 0;
            }

            if (scene.Container is not { } container)
            {
                Ended = true;
                return 0;
            }

            var held = container.Read();
            var room = container.GetCapacity() - held.Total;
            if (room <= 0)
            {
                _reason ??= ExportBusWork.RoomReason;
                _waitsForRoom = true;
                Ended = true;
                return 0;
            }

            if (!held.IsEmpty && !rule.Accepts(held))
            {
                if (!_slot.Filter.Rules.Any(other => other.Accepts(held))) _reason ??= MismatchReason;
                return 0;
            }

            var policy = _policies.PolicyOf(rule.RuleId);
            var buckets = Matching(scene, rule);
            var plan = QuantityPlanner.Plan(policy, buckets.Sum(bucket => bucket.View.Contents.Total), held.Total,
                _latch.IsRestocking(_slot.Ordinal, rule.RuleId));
            _latch.Set(_slot.Ordinal, rule.RuleId, plan.Restocking);
            if (plan.Allowed <= 0)
            {
                _reason ??= StopReason(plan.Stop);
                _waitsForLiquid |= plan.Stop == QuantityStop.SourceFloor;
                return 0;
            }

            if (buckets.Count == 0)
            {
                _waitsForLiquid = true;
                return 0;
            }

            var moved = Pour(buckets.OrderBy(bucket => held.IsEmpty || bucket.View.Contents.SameLiquids(held) ? 0 : 1)
                .Select(bucket => new FluidBucketTarget(bucket.CellToken, bucket.View.Slot)), plan.Allowed, scene, container);
            _moved += moved;
            if (_fault) return moved;
            var level = container.Read().Total;
            if (QuantityPlanner.IsFilled(policy, level)) _latch.Set(_slot.Ordinal, rule.RuleId, false);
            // Also when the network's kept volume ended the visit: liquid arriving there raises what may move.
            else if (level < container.GetCapacity() && !Ended) _waitsForLiquid = true;

            return moved;
        }

        internal BusRunResult Result() => new(_moved, 0, _reason, _fault ? BusWait.Fault
            : _waitsForRoom ? BusWait.Room : _waitsForLiquid ? BusWait.Items : BusWait.None);

        private long Pour(IEnumerable<FluidBucketTarget> targets, long allowed, FluidTransferScene scene, Ports.IFluidEndpoint container)
        {
            long moved = 0;
            foreach (var target in targets)
            {
                if (moved >= allowed) break;
                if (!_mover.IsCurrent(_slot.Ordinal))
                {
                    Ended = true;
                    break;
                }

                var before = container.Read().Total;
                if (before >= container.GetCapacity()) break;
                var result = _mover.Execute(FluidTransferKind.Fill, target, allowed - moved, scene);
                if (result.Outcome == FluidTransferOutcome.Uncertain)
                {
                    _reason = UncertainReason;
                    _fault = true;
                    Ended = true;
                    break;
                }

                if (result.Outcome != FluidTransferOutcome.Moved || result.Amount <= 0)
                {
                    _reason ??= _mover.ReasonKey(result.Outcome, result.Reason);
                    continue;
                }

                moved += result.Amount;
                if (container.Read().Total > before) continue;
                // A filter that keeps nothing would drain the network into a container that never fills.
                _reason = FilteredReason;
                _fault = true;
                Ended = true;
                break;
            }

            return moved;
        }
    }
}
