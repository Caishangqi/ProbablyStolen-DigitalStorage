using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Moves liquid between the linked containers of a bus and the fluid cells of its network, through the same transfer
/// service the terminal uses.
/// </summary>
internal sealed class FluidBusStrategy : IFluidBusStrategy
{
    private readonly StorageService _storage;
    private readonly CategoryLog _transfers;

    internal FluidBusStrategy(StorageService storage, CategoryLog transfers)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
    }

    /// <inheritdoc />
    public (BusRunResult Result, bool More) Import(GameItem bus, int ordinal, GameItem container, BusFluidFilter filter,
        IBusQuantityPolicySource policies, RestockLatch latch, Func<int, bool> isCurrent)
    {
        try
        {
            var scene = _storage.FluidScene(_storage.ReadFluids(bus, protectInvalidRecord: true), Open(container));
            return FluidBusWork.Import(ordinal, filter, policies, latch, scene, new Mover(this, isCurrent));
        }
        catch (Exception error)
        {
            return (Failed(error), false);
        }
    }

    /// <inheritdoc />
    public ExportBusRun Export(GameItem bus, IReadOnlyList<FluidExportTarget> targets, IBusQuantityPolicySource policies,
        BusSchedulingMode mode, BusScheduleCursor cursor, Random random, RestockLatch latch, Func<int, bool> isCurrent)
    {
        try
        {
            var mover = new Mover(this, isCurrent);
            FluidReading? reading = null;
            var slots = targets.Select(target => new FluidExportSlot(target.Ordinal, target.Filter, () =>
            {
                // A cell protected by an earlier slot must not stay in the scene.
                if (mover.TakeStale()) reading = null;
                reading ??= _storage.ReadFluids(bus, protectInvalidRecord: true);
                return _storage.FluidScene(reading, Open(target.Container));
            })).ToArray();
            return FluidBusWork.Export(slots, policies, mode, cursor, random, latch, mover);
        }
        catch (Exception error)
        {
            var failed = Failed(error);
            return new ExportBusRun(targets.ToDictionary(target => target.Ordinal, _ => failed), false, false);
        }
    }

    // A fault in native or other mod code must not stop the other buses.
    private BusRunResult Failed(Exception error)
    {
        _transfers.Error("bus_run_failed", $"Moving liquid for a bus failed ({error.GetType().Name}).");
        return new BusRunResult(0, 0, ExportBusWork.FailedReason, BusWait.Fault);
    }

    private static FluidContainerContext? Open(GameItem container) =>
        FluidContainerItemStrategy.Instance.FindCarriedContext(container, out _);

    private sealed class Mover : IFluidBusMover
    {
        private readonly FluidBusStrategy _owner;
        private readonly Func<int, bool> _isCurrent;
        private bool _stale;

        internal Mover(FluidBusStrategy owner, Func<int, bool> isCurrent) => (_owner, _isCurrent) = (owner, isCurrent);

        internal bool TakeStale()
        {
            var stale = _stale;
            _stale = false;
            return stale;
        }

        public FluidTransferResult Execute(FluidTransferKind kind, FluidBucketTarget? target, long amount, FluidTransferScene scene)
        {
            var storage = _owner._storage;
            var result = FluidCellSettlement.Execute(storage.FluidTransfers,
                new FluidTransferRequest(storage.NextFluidRequestId(), kind, target, amount), scene);
            if (result.Outcome != FluidTransferOutcome.Uncertain) return result;
            _stale = true;
            _owner._transfers.Error("bus_fluid_uncertain", "A bus could not confirm a liquid transfer; the slot stopped and the cell is protected.");
            return result;
        }

        public bool IsCurrent(int ordinal) => _isCurrent(ordinal);

        public string? ReasonKey(FluidTransferOutcome outcome, FluidStoreReason reason) => FluidDropHint.ReasonKey(outcome, reason);
    }
}
