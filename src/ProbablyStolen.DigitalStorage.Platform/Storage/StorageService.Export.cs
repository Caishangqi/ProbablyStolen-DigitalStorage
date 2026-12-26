using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed partial class StorageService
{
    /// <summary>
    /// Mounts the network of a bus once for a whole export run. Reading the stock and every extraction of the run share
    /// the mounted cells, so the cells are read once; disposing the session settles them.
    /// </summary>
    internal ExportSession BeginExport(GameItem bus, TransferOperation operation)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (operation == null) throw new ArgumentNullException(nameof(operation));
        _contentsUncertain = false;
        var run = InventoryPolicies.Run;
        return new ExportSession(this, Mount(Connect(bus), operation), operation, run);
    }

    /// <summary>One export run over a mounted network.</summary>
    internal sealed class ExportSession : IDisposable
    {
        private readonly StorageService _owner;
        private readonly MountedNetwork _mounted;
        private readonly TransferOperation _operation;
        private readonly IReadOnlyList<BasicCellInventory> _sources;
        private readonly long _run;
        private long _moved;
        private bool _failed;
        private bool _disposed;

        internal ExportSession(StorageService owner, MountedNetwork mounted, TransferOperation operation, long run)
        {
            (_owner, _mounted, _operation) = (owner, mounted, operation);
            _run = run;
            _sources = mounted.ExtractOrder();
        }

        /// <summary>Gets whether the network is online.</summary>
        internal bool Online => _owner.SameRun(_run) && _mounted.Network.Online;

        /// <summary>Reads the units of every key in the network.</summary>
        internal KeyCounter ReadStock()
        {
            var counter = new KeyCounter();
            if (Online) _mounted.Storage.GetAvailableStacks(counter);
            return counter;
        }

        /// <summary>
        /// Moves root items of a key into a target grid, one at a time, until <paramref name="maxPieces"/> roots or
        /// <paramref name="maxUnits"/> units have left or something stops the move. Free cells take whole roots only;
        /// a stack already in the target may be topped up with part of a root, the rest going back to its page.
        /// </summary>
        internal ExportStep Export(ItemKey key, GameInventory target, int maxPieces, long maxUnits, Func<bool>? configIsCurrent = null,
            ExportRefusals? refusals = null, ExportMoveProfile? profile = null)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (_disposed) throw new ObjectDisposedException(nameof(ExportSession));
            if (!Online) return new ExportStep(0, 0, ExportStop.Offline);
            if (_failed) return new ExportStep(0, 0, ExportStop.Failed);

            var pieces = 0;
            long units = 0;
            while (pieces < maxPieces && units < maxUnits)
            {
                if (!_owner.SameRun(_run)) return Fail(pieces, units);
                if (configIsCurrent?.Invoke() == false) return new ExportStep(pieces, units, ExportStop.Offline);
                var sink = new InventoryRootSink(target, useNativeDragSearch: true, operation: _operation,
                    exportUnitLimit: maxUnits - units, inventoryPolicies: _owner.InventoryPolicies, exportConfigIsCurrent: configIsCurrent,
                    refusals: refusals, profile: profile);
                ExtractResult result;
                try
                {
                    result = ExtractNextRoot(key, sink);
                }
                catch (Exception error)
                {
                    _failed = true;
                    _owner.MarkExtractFailure(error);
                    _operation.Record(error);
                    return new ExportStep(pieces, units, ExportStop.Failed);
                }

                var stop = result.StoppedBy;
                if (stop.Outcome == TransferOutcome.Unowned || result.ExtractedUnits != sink.MovedUnits)
                {
                    _operation.RecordUnowned();
                    return Fail(pieces, units);
                }

                if (result.ExtractedUnits > 0)
                {
                    pieces++;
                    units += result.ExtractedUnits;
                    _moved += result.ExtractedUnits;
                    continue;
                }

                if (stop.Outcome == TransferOutcome.SourceEmpty) return new ExportStep(pieces, units, ExportStop.SourceEmpty);
                if (stop.Rejection == StoreRejection.RequestFilled) return new ExportStep(pieces, units, ExportStop.LimitReached);
                return new ExportStep(pieces, units, ExportStop.Room);
            }

            return new ExportStep(pieces, units, ExportStop.None);
        }

        private ExtractResult ExtractNextRoot(ItemKey key, InventoryRootSink sink)
        {
            foreach (var inventory in _sources)
            {
                if (!inventory.View.Contains(key)) continue;
                var result = inventory.ExtractFirstRoot(key, sink, Player);
                if (result.StoppedBy.Outcome != TransferOutcome.SourceEmpty) return result;
            }

            return new ExtractResult(0, TransferStep.SourceEmpty, new StorageChangeSet());
        }

        private ExportStep Fail(int pieces, long units)
        {
            _failed = true;
            _owner._contentsUncertain = true;
            return new ExportStep(pieces, units, ExportStop.Failed);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_owner.SameRun(_run)) return;
            _owner.Settle(_mounted);
            _owner.QueueMountedPages(_mounted);
            if (_moved > 0) _owner.NotifyExtracted();
        }
    }
}
