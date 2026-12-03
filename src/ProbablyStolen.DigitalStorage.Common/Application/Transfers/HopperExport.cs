using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>Exports at most one allowlisted whole stack, respecting the native per-identifier keep amount.</summary>
public static class HopperExport
{
    /// <summary>Tries one activation. An empty allowlist or a full destination leaves all items stored.</summary>
    public static ExtractResult? TryMove(IRootStorage storage, ISet<string> allowed, int keep, IRootSink destination,
        IActionSource source)
    {
        if (allowed.Count == 0) return null;
        var available = new KeyCounter();
        storage.GetAvailableStacks(available);
        foreach (var group in available.Snapshot().Where(pair => allowed.Contains(pair.Key.Identifier))
                     .GroupBy(pair => pair.Key.Identifier))
        {
            var transferable = group.Sum(pair => pair.Value) - keep;
            if (transferable <= 0) continue;
            var sink = new KeepAmountSink(destination, transferable);
            foreach (var pair in group)
            {
                // A one-unit request takes the first whole root, even when it contains multiple units.
                var result = storage.Extract(pair.Key, 1, sink, Actionable.Modulate, source);
                if (result.ExtractedUnits > 0 || result.StoppedBy.Outcome is TransferOutcome.Unowned or TransferOutcome.Returned)
                    return result;
            }
        }
        return null;
    }

    private sealed class KeepAmountSink : IRootSink
    {
        private readonly IRootSink _target;
        private readonly long _available;
        internal KeepAmountSink(IRootSink target, long available) => (_target, _available) = (target, available);
        public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source) => root.Units <= _available
            ? _target.Accept(root, mode, source) : TransferStep.Rejected(StoreRejection.RequestFilled);
    }
}
