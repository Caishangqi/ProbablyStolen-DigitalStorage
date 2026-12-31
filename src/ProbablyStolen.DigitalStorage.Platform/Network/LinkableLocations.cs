using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

internal static class LinkableLocations
{
    // Not every build has this item. It is either on the after-hours ground or parked outside the store inventories.
    private const string HiddenStashId = "dumping_ground_stash";
    private const int MaximumDepth = 64;

    /// <summary>Gets whether a controller can be reached from another inventory: it must be somewhere in the store.</summary>
    internal static bool AllowsController(GameItem controller) => IsAllowed(controller, parkedStash: false);

    /// <summary>Gets whether a bridge can connect: in the store, or in the hidden stash while it is parked.</summary>
    internal static bool AllowsBridge(GameItem bridge) => IsAllowed(bridge, parkedStash: true);

    private static bool IsAllowed(GameItem machine, bool parkedStash)
    {
        if (EmporiumEntry.Instance is not { } entry || machine.parentInventory is not GameGridInventory ||
            !GeneralHelper.IsItemOwned(machine) || !NativeNetworkScanner.CanAccessGrid(machine)) return false;
        GameItem? outermost = null;
        GameInventory root = machine.parentInventory;
        for (var depth = 0; root.GetParentItem() is { } owner; depth++)
        {
            if (depth == MaximumDepth || !NativeNetworkScanner.IsLiveMachine(owner) || owner.parentInventory is not { } next) return false;
            outermost = owner;
            root = next;
        }

        if (NativeNetworkScanner.StoreRoots(entry).Any(candidate => IsWithin(root, candidate))) return true;
        // Without the filter the night pass would age and run what the stash's cells hold.
        return parkedStash && GamePatchStatus.IsActive(GameFeature.HiddenStashScanFilter) && outermost?.identifier == HiddenStashId && !ReferenceEquals(root, entry.afterhourInventory) &&
            !IsWithin(root, entry.afterhourWindow);
    }

    private static bool IsWithin(GameInventory inventory, GraphNodeStorage? root) =>
        root != null && (ReferenceEquals(inventory, root) || GraphUtils.FindParentEquals(inventory, root));
}
