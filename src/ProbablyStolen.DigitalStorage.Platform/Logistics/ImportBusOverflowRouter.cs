using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

internal static class ImportBusOverflowRouter
{
    internal static bool CanOffer(bool ranNative, bool nativeReentry, bool nativeHandled) =>
        ranNative && !nativeReentry && !nativeHandled;

    internal static bool StopsFallback(OverflowOutcome outcome) => outcome != OverflowOutcome.PendingFallback;

    internal static bool LinksSource<TInventory>(ImportBusSlotConfig slot, TInventory source, Func<BusTargetKey, TInventory?> resolve)
        where TInventory : class => slot.Target is { } target && ReferenceEquals(resolve(target), source);

    internal static OverflowOutcome Route<TBus>(IEnumerable<TBus> buses, Func<TBus, int> uniqueId,
        Func<TBus, IEnumerable<int>> ordinals, Func<TBus, int, OverflowOutcome> offer)
    {
        foreach (var bus in buses.OrderBy(uniqueId).ToArray())
        {
            foreach (var ordinal in ordinals(bus).OrderBy(value => value).ToArray())
            {
                var outcome = offer(bus, ordinal);
                if (StopsFallback(outcome)) return outcome;
            }
        }

        return OverflowOutcome.PendingFallback;
    }
}
