using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal static class NetworkStoreAdmission
{
    internal const string UnsupportedKey = "terminal_storage_unsupported_item";
    internal const string NotOwnedKey = "terminal_storage_reject_not_owned";
    internal const string NetworkMemberKey = "terminal_storage_reject_network_member";
    internal const string DriveBayKey = "terminal_storage_reject_drive_bay";
    internal const string LockedSourceKey = "bus_refuse_locked";

    internal static string? SourceRefusal(GameItem item)
    {
        if (NativeCellResolver.IsInDriveBay(item)) return DriveBayKey;
        if (StoredItemVisibility.IsStoredInventory(item.parentInventory)) return UnsupportedKey;
        return GeneralHelper.IsItemOwned(item) ? null : NotOwnedKey;
    }

    internal static string? Refusal(GameItem item, NativeGridSnapshot snapshot, Grid grid)
    {
        if (SourceRefusal(item) is { } refusal) return refusal;
        if (NativeNetworkScanner.IsNetworkMachine(item))
            foreach (var node in grid.Nodes)
                if (ReferenceEquals(snapshot.FindMachine(node), item)) return NetworkMemberKey;

        var focus = snapshot.FindMachine(grid.Nodes[0]);
        return focus.parentInventory is { } home && GraphUtils.FindParentEquals(home, item) ? NetworkMemberKey : null;
    }

    internal static bool CanRemoveWhole(GameItem item) => item.parentInventory is not { } source ||
        source.childItems.Contains(item) && item.MayRemove() && item.MaxNumRemove() >= item.unitCount;

    // CheckShapePlacement checks geometry and state. The ordinary native acceptance path checks ancestry separately.
    internal static bool HasValidParent(GameItem item, GameInventory target) => !GraphUtils.FindParentEquals(target, item);
}
