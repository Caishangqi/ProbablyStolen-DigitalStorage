using System;
using System.Collections.Generic;

// Only member shapes are used. The fixture never runs an upstream or native game method.
namespace DsStocking
{
    internal static class Stocker
    {
        internal sealed class Put { }
        internal sealed class Candidate { }

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, long allowance,
            out string failed, out long seen, out bool stop) => throw new NotSupportedException();

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, long allowance,
            out string failed, out long seen, out bool stop, out bool merged) => throw new NotSupportedException();

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, long allowance,
            out string failed, out long seen, out bool stop, ref int changed) => throw new NotSupportedException();

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, int allowance,
            out string failed, out long seen, out bool stop) => throw new NotSupportedException();
    }

    internal static class Sources
    {
        internal static List<Found> Collect() => throw new NotSupportedException();

        internal static List<GameItem> Collect(int change) => throw new NotSupportedException();

        internal static string MachineWorkingReason(GameItem renamedParameter) => throw new NotSupportedException();

        internal static bool MachineWorkingReason(GameInventory inventory) => throw new NotSupportedException();
    }

    internal static class KeepRules
    {
        internal static bool ContainerKept(GameItem container) => container.identifier switch
        {
            "kept" => true,
            "keep_rule_error" => throw new InvalidOperationException(),
            _ => false
        };
    }

    internal sealed class Found
    {
        internal GameItem? Item = null;
        internal GameItem? Holder = null;
        internal string? Where = null;
        internal string? Block = null;
    }
}

internal sealed class StoreClient { }

internal static class ItemPinHelper
{
    internal static bool IsPinned(GameItem item) => item.IsTag("PINNED_TAG");
}

internal static class LockHelper
{
    internal static bool IsCurrentlyLocked(GameItem item) =>
        item.Owned && item.IsTag("LOCKED_CONTAINER_TAG") && item.IsTag("LOCK_STATUS");
}

internal static class ModHelper
{
    internal static bool IsOutsideStore() => false;
}

internal static class DebrisHelper
{
    internal static bool IsDebris(GameItem item) => false;
}
