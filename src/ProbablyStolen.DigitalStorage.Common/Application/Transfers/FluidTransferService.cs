using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// Moves liquid between one player container and one bucket, and drains buckets. Game thread only.
/// </summary>
/// <remarks>
/// The container is written first in both directions: its state comes only from this request, so a snapshot restores
/// it exactly. A bucket changes only through its cell's rules and cannot be put back that way; when its state is not
/// confirmed the cell is protected and the request is never replayed.
/// </remarks>
public sealed class FluidTransferService
{
    private readonly FluidOperationLedger _ledger;
    private readonly IActionSource _source;
    private bool _committing;

    /// <summary>Creates a service over the session ledger.</summary>
    public FluidTransferService(FluidOperationLedger ledger, IActionSource source)
    {
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    /// <summary>Gets what the request would do now, without changing anything.</summary>
    public FluidDropPreview Preview(FluidTransferRequest request, FluidTransferScene scene)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (scene == null) throw new ArgumentNullException(nameof(scene));
        var plan = Plan(request, scene, out var blocked);
        return plan == null ? FluidDropPreview.Blocked(blocked.Outcome, blocked.Reason, request.Target) : FluidDropPreview.Of(plan);
    }

    /// <summary>Runs a deposit or fill once.</summary>
    public FluidTransferResult Execute(FluidTransferRequest request, FluidTransferScene scene)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (scene == null) throw new ArgumentNullException(nameof(scene));
        if (_committing) return FluidTransferResult.Nothing(FluidTransferOutcome.Busy, FluidStoreReason.None, request.Target);
        if (!_ledger.TryBegin(request.RequestId))
            return FluidTransferResult.Nothing(FluidTransferOutcome.Duplicate, FluidStoreReason.None, request.Target);

        _committing = true;
        try
        {
            return Commit(request, scene);
        }
        finally
        {
            _committing = false;
        }
    }

    /// <summary>Empties the chosen buckets one by one; each counts only when it reads back empty.</summary>
    public FluidDrainResult Drain(FluidDrainRequest request, FluidTransferScene scene)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (scene == null) throw new ArgumentNullException(nameof(scene));
        if (_committing) return FluidDrainResult.Refused(FluidTransferOutcome.Busy);
        if (!_ledger.TryBegin(request.RequestId)) return FluidDrainResult.Refused(FluidTransferOutcome.Duplicate);

        _committing = true;
        try
        {
            var entries = new List<FluidDrainEntry>();
            var protectedCells = new HashSet<int>();
            foreach (var target in request.Targets)
            {
                var entry = protectedCells.Contains(target.CellToken)
                    ? FluidDrainEntry.Skipped(target, FluidTransferOutcome.Unavailable, FluidStoreReason.None)
                    : DrainOne(target, scene);
                if (entry.Outcome == FluidTransferOutcome.Uncertain) protectedCells.Add(target.CellToken);
                entries.Add(entry);
            }
            return new FluidDrainResult(FluidTransferOutcome.Moved, entries);
        }
        finally
        {
            _committing = false;
        }
    }

    private FluidTransferResult Commit(FluidTransferRequest request, FluidTransferScene scene)
    {
        var plan = Plan(request, scene, out var blocked);
        if (plan == null) return FluidTransferResult.Nothing(blocked.Outcome, blocked.Reason, request.Target);
        if (request.Stamp != null && !request.Stamp.Equals(plan.Stamp))
            return FluidTransferResult.Nothing(FluidTransferOutcome.Replan, FluidStoreReason.None, plan.Target);
        return request.Kind == FluidTransferKind.Deposit
            ? CommitDeposit(plan, scene)
            : CommitFill(plan, scene);
    }

    private FluidTransferResult CommitDeposit(FluidTransferPlan plan, FluidTransferScene scene)
    {
        var container = scene.Container!;
        var before = plan.Giver;
        var taken = Leave(before, plan.Moved);
        switch (WriteContainer(container, taken))
        {
            case FluidWriteOutcome.Refused:
                return FluidTransferResult.Nothing(FluidTransferOutcome.Rejected, FluidStoreReason.Refused, plan.Target);
            case FluidWriteOutcome.Mismatch:
                return Restore(container, before, plan.Target, FluidStoreReason.Refused);
        }

        // The full source is offered again so the rule sees every component; the same state splits the same way.
        scene.BeginCellMutation?.Invoke(plan.Target.CellToken);
        var stored = plan.Cell.Storage.Insert(before, plan.Moved.Total, plan.Slot, mayMix: true, Actionable.Modulate, _source);
        if (!stored.LiquidWriteUncertain && stored.Moved.IsEmpty)
        {
            var restored = Restore(container, before, plan.Target, stored.Reason, stored.CellChanged);
            return stored.Reason == FluidStoreReason.Uncertain ? Protect(scene.Guard, plan, stored.Moved) : restored;
        }
        if (stored.LiquidWriteUncertain || stored.Reason == FluidStoreReason.Uncertain)
            return Protect(scene.Guard, plan, stored.Moved);
        if (!stored.Moved.SameAmounts(plan.Moved))
        {
            if (WriteContainer(container, Leave(before, stored.Moved)) != FluidWriteOutcome.Written)
                return Protect(scene.Guard, plan, stored.Moved);
        }

        var conserved = container.Read().SameAmounts(Leave(before, stored.Moved)) &&
            BucketOf(plan.Cell.Storage, plan.Slot).SameAmounts(plan.Receiver.Plus(stored.Moved));
        return conserved
            ? new FluidTransferResult(FluidTransferOutcome.Moved, Reason(plan.Reason, stored.Reason), plan.Target, stored.Moved, cellChanged: true)
            : Protect(scene.Guard, plan, stored.Moved);
    }

    private FluidTransferResult CommitFill(FluidTransferPlan plan, FluidTransferScene scene)
    {
        var container = scene.Container!;
        var before = plan.Receiver;
        switch (WriteContainer(container, plan.ReceiverAfter))
        {
            case FluidWriteOutcome.Refused:
                return FluidTransferResult.Nothing(FluidTransferOutcome.Rejected, FluidStoreReason.Refused, plan.Target);
            case FluidWriteOutcome.Mismatch:
                return Restore(container, before, plan.Target, FluidStoreReason.Refused);
        }

        scene.BeginCellMutation?.Invoke(plan.Target.CellToken);
        var taken = plan.Cell.Storage.Extract(plan.Slot, plan.Moved.Total, Actionable.Modulate, _source);
        if (taken.Moved.IsEmpty)
        {
            // A bucket write that was not confirmed may have happened; the container keeps the liquid rather than
            // risk losing it.
            if (taken.LiquidWriteUncertain) return Protect(scene.Guard, plan, FluidMixture.Empty);
            var restored = Restore(container, before, plan.Target, taken.Reason, taken.CellChanged);
            return taken.Reason == FluidStoreReason.Uncertain ? Protect(scene.Guard, plan, FluidMixture.Empty) : restored;
        }

        FluidReceivePreview? receivePreview;
        FluidMixture filled;
        if (plan.ReceivePreview != null && taken.Moved.SameAmounts(plan.Moved))
        {
            receivePreview = plan.ReceivePreview;
            filled = plan.ReceiverAfter;
        }
        else
        {
            try
            {
                filled = ReceiveFor(container, before, taken.Moved, out receivePreview);
            }
            catch (Exception)
            {
                return Protect(scene.Guard, plan, taken.Moved);
            }
        }
        if (!container.Read().SameAmounts(filled) && WriteContainer(container, filled) != FluidWriteOutcome.Written)
            return Protect(scene.Guard, plan, taken.Moved);
        if (receivePreview != null && container is IFluidReceiveEndpoint receiveEndpoint)
        {
            try
            {
                if (!receiveEndpoint.ApplyReceive(taken.Moved, receivePreview))
                    return Protect(scene.Guard, plan, taken.Moved);
            }
            catch (Exception)
            {
                return Protect(scene.Guard, plan, taken.Moved);
            }
        }
        if (taken.Reason == FluidStoreReason.Uncertain) return Protect(scene.Guard, plan, taken.Moved);

        var conserved = container.Read().SameAmounts(filled) &&
            BucketOf(plan.Cell.Storage, plan.Slot).SameAmounts(plan.Giver.Minus(taken.Moved));
        return conserved
            ? new FluidTransferResult(FluidTransferOutcome.Moved, plan.Reason, plan.Target, taken.Moved, cellChanged: true)
            : Protect(scene.Guard, plan, taken.Moved);
    }

    private FluidDrainEntry DrainOne(FluidBucketTarget target, FluidTransferScene scene)
    {
        if (!scene.Online) return FluidDrainEntry.Skipped(target, FluidTransferOutcome.Unavailable, FluidStoreReason.None);
        var cell = scene.Cells.FirstOrDefault(mount => mount.CellToken == target.CellToken);
        if (cell == null) return FluidDrainEntry.Skipped(target, FluidTransferOutcome.Unavailable, FluidStoreReason.None);
        var before = BucketOf(cell.Storage, target.Slot);
        if (before.IsEmpty) return FluidDrainEntry.Skipped(target, FluidTransferOutcome.Rejected, FluidStoreReason.Empty);

        scene.BeginCellMutation?.Invoke(target.CellToken);
        var drained = cell.Storage.Extract(target.Slot, before.Total, Actionable.Modulate, _source);
        if (drained.Moved.IsEmpty)
        {
            if (drained.Reason != FluidStoreReason.Uncertain)
                return FluidDrainEntry.Skipped(target, FluidTransferOutcome.Rejected, drained.Reason);
            scene.Guard.Protect(target.CellToken);
            return new FluidDrainEntry(target, FluidTransferOutcome.Uncertain, drained.Reason, 0);
        }

        if (drained.Reason == FluidStoreReason.Uncertain || !BucketOf(cell.Storage, target.Slot).IsEmpty)
        {
            scene.Guard.Protect(target.CellToken);
            return new FluidDrainEntry(target, FluidTransferOutcome.Uncertain, FluidStoreReason.Uncertain, drained.Extracted);
        }

        return new FluidDrainEntry(target, FluidTransferOutcome.Moved, FluidStoreReason.None, drained.Extracted);
    }

    private FluidTransferPlan? Plan(FluidTransferRequest request, FluidTransferScene scene, out Blocked blocked)
    {
        blocked = default;
        if (!scene.Online || scene.Container == null)
        {
            blocked = new Blocked(FluidTransferOutcome.Unavailable, FluidStoreReason.None);
            return null;
        }

        return request.Kind == FluidTransferKind.Deposit
            ? PlanDeposit(request, scene, out blocked)
            : PlanFill(request, scene, out blocked);
    }

    private FluidTransferPlan? PlanDeposit(FluidTransferRequest request, FluidTransferScene scene, out Blocked blocked)
    {
        blocked = default;
        var source = scene.Container!.Read();
        if (source.IsEmpty)
        {
            blocked = new Blocked(FluidTransferOutcome.Rejected, FluidStoreReason.Empty);
            return null;
        }

        var wanted = Math.Min(request.RequestedAmount, source.Total);
        FluidStoreReason? best = null;
        foreach (var (cell, mayMix) in DepositOrder(request, scene, source))
        {
            var offer = cell.Storage.Insert(source, wanted, request.Target?.Slot, mayMix, Actionable.Simulate, _source);
            if (offer.Inserted == 0 || offer.Slot == null)
            {
                if (best == null || offer.Reason != FluidStoreReason.Mismatch) best = offer.Reason;
                continue;
            }

            var bucket = BucketOf(cell.Storage, offer.Slot.Value);
            return new FluidTransferPlan(cell, offer.Slot.Value, source, bucket, offer.Moved, Receive(bucket, offer.Moved),
                offer.Reason, FluidDilution.Warnings(bucket, offer.Moved));
        }

        blocked = best == null && request.Target != null
            ? new Blocked(FluidTransferOutcome.Unavailable, FluidStoreReason.None)
            : new Blocked(FluidTransferOutcome.Rejected, best ?? FluidStoreReason.Mismatch);
        return null;
    }

    private FluidTransferPlan? PlanFill(FluidTransferRequest request, FluidTransferScene scene, out Blocked blocked)
    {
        blocked = default;
        var target = request.Target!.Value;
        var cell = scene.Cells.FirstOrDefault(mount => mount.CellToken == target.CellToken);
        if (cell == null)
        {
            blocked = new Blocked(FluidTransferOutcome.Unavailable, FluidStoreReason.None);
            return null;
        }

        var view = ViewOf(cell.Storage, target.Slot);
        var container = scene.Container!.Read();
        var room = scene.Container.GetCapacity() - container.Total;
        var reason = view == null ? FluidStoreReason.Empty
            : !container.IsEmpty && !FluidRuleMatcher.Accepts(view.Rule, container) ? FluidStoreReason.Mismatch
            : room <= 0 ? FluidStoreReason.TargetFull
            : FluidStoreReason.None;
        if (reason != FluidStoreReason.None)
        {
            blocked = new Blocked(FluidTransferOutcome.Rejected, reason);
            return null;
        }

        var amount = Math.Min(request.RequestedAmount, Math.Min(room, view!.Contents.Total));
        var offer = cell.Storage.Extract(target.Slot, amount, Actionable.Simulate, _source);
        if (offer.Moved.IsEmpty)
        {
            blocked = new Blocked(FluidTransferOutcome.Rejected, offer.Reason);
            return null;
        }

        var limit = amount == request.RequestedAmount ? FluidStoreReason.None
            : amount == room ? FluidStoreReason.TargetFull
            : FluidStoreReason.Empty;
        FluidReceivePreview? receivePreview;
        try
        {
            receivePreview = (scene.Container as IFluidReceiveEndpoint)?.PreviewReceive(offer.Moved);
        }
        catch (Exception)
        {
            blocked = new Blocked(FluidTransferOutcome.Rejected, FluidStoreReason.Refused);
            return null;
        }
        var received = receivePreview?.Received ?? offer.Moved;
        return new FluidTransferPlan(cell, target.Slot, view.Contents, container, offer.Moved,
            Receive(container, received), limit, Array.Empty<FluidDilutionWarning>(), receivePreview);
    }

    // Priority decides first. Inside a priority group every cell is tried without mixing before any slot of the group
    // may take liquid into other liquids, so an empty slot in a later cell wins over mixing in an earlier one.
    private IEnumerable<(FluidCellMount Cell, bool MayMix)> DepositOrder(FluidTransferRequest request, FluidTransferScene scene,
        FluidMixture source)
    {
        if (request.Target is { } target)
            return scene.Cells.Where(mount => mount.CellToken == target.CellToken).Select(mount => (mount, true));
        var network = new NetworkStorage();
        foreach (var mount in scene.Cells) network.Mount(mount.Storage, mount.Priority);
        return network.FluidInsertGroups(source, _source).SelectMany(group =>
        {
            var cells = group.Select(storage => scene.Cells.First(mount => ReferenceEquals(mount.Storage, storage))).ToArray();
            return cells.Select(cell => (cell, false)).Concat(cells.Select(cell => (cell, true)));
        });
    }

    private static FluidMixture ReceiveFor(IFluidEndpoint container, FluidMixture receiver, FluidMixture incoming,
        out FluidReceivePreview? preview)
    {
        preview = (container as IFluidReceiveEndpoint)?.PreviewReceive(incoming);
        return Receive(receiver, preview?.Received ?? incoming);
    }

    private static FluidTransferResult Restore(IFluidEndpoint container, FluidMixture before, FluidBucketTarget target,
        FluidStoreReason reason, bool cellChanged = false)
    {
        WriteContainer(container, before);
        try
        {
            if (container.Read().Equals(before))
                return new FluidTransferResult(FluidTransferOutcome.Restored, reason, target, FluidMixture.Empty, cellChanged);
        }
        catch (Exception)
        {
            // Source state is uncertain if it cannot be read back and compared with the snapshot.
        }
        return new FluidTransferResult(FluidTransferOutcome.Uncertain, FluidStoreReason.Uncertain, target, FluidMixture.Empty, cellChanged);
    }

    private static FluidWriteOutcome WriteContainer(IFluidEndpoint container, FluidMixture contents)
    {
        try
        {
            return container.Write(contents);
        }
        catch (Exception)
        {
            return FluidWriteOutcome.Mismatch;
        }
    }

    private static FluidTransferResult Protect(IFluidCellGuard guard, FluidTransferPlan plan, FluidMixture moved)
    {
        guard.Protect(plan.Target.CellToken);
        return new FluidTransferResult(FluidTransferOutcome.Uncertain, FluidStoreReason.Uncertain, plan.Target, moved, cellChanged: true);
    }

    private static FluidStoreReason Reason(FluidStoreReason planned, FluidStoreReason stored) =>
        stored == FluidStoreReason.None ? planned : stored;

    // What a container holds after liquid left it: an emptied container loses its temperature and labels.
    private static FluidMixture Leave(FluidMixture before, FluidMixture moved)
    {
        var left = before.Minus(moved);
        return left.IsEmpty ? FluidMixture.Empty : left.WithLabels(FluidLabelRules.OnPouredOut(before.Labels, nowEmpty: false));
    }

    private static FluidMixture Receive(FluidMixture receiver, FluidMixture incoming) => receiver.Plus(incoming)
        .WithTemperature(FluidTemperature.Mix(receiver, incoming))
        .WithLabels(FluidLabelRules.OnReceive(receiver.Labels, receiver.IsEmpty, incoming.Labels));

    private static FluidMixture BucketOf(IFluidStorage storage, FluidSlotRef slot) =>
        ViewOf(storage, slot)?.Contents ?? FluidMixture.Empty;

    private static FluidBucketView? ViewOf(IFluidStorage storage, FluidSlotRef slot)
    {
        var buckets = new List<FluidBucketView>();
        storage.GetAvailableBuckets(buckets);
        return buckets.FirstOrDefault(bucket => bucket.Slot == slot);
    }

    private readonly struct Blocked
    {
        internal Blocked(FluidTransferOutcome outcome, FluidStoreReason reason)
        {
            Outcome = outcome;
            Reason = reason;
        }

        internal FluidTransferOutcome Outcome { get; }

        internal FluidStoreReason Reason { get; }
    }
}
