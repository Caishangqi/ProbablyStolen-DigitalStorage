using System;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

/// <summary>Whether a bridge reaches the controller it is linked to; power does not matter.</summary>
internal enum NetworkBridgeStatus
{
    Unlinked,

    /// <summary>The saved link is damaged or written by a newer version. It is kept until the player links again or unlinks.</summary>
    Unreadable,

    /// <summary>The controller is gone, or one of the two is where links are not allowed.</summary>
    Unreachable,
    Linked
}

internal sealed class NetworkBridge
{
    internal NetworkBridge(GameItem item) => Item = item ?? throw new ArgumentNullException(nameof(item));

    internal GameItem Item { get; }

    internal NetworkBridgeStatus Status { get; private set; }

    internal int LinkTarget { get; private set; }

    /// <summary>Gets the linked controller wherever it is, even when it cannot be reached.</summary>
    internal GameItem? Controller { get; private set; }

    internal bool IsActive => Status == NetworkBridgeStatus.Linked;

    /// <summary>Reads the link and both locations again.</summary>
    /// <returns>True when the bridge now connects to another controller, or started or stopped connecting.</returns>
    internal bool UpdateStatus(Func<int, GameItem?> findController)
    {
        var connected = IsActive ? Controller : null;
        var link = NetworkBridgeItem.GetLinkTarget(Item, out var target);
        LinkTarget = target;
        Controller = link == NetworkBridgeItem.LinkRecord.Valid ? findController(target) : null;
        Status = link switch
        {
            NetworkBridgeItem.LinkRecord.None => NetworkBridgeStatus.Unlinked,
            NetworkBridgeItem.LinkRecord.Unreadable => NetworkBridgeStatus.Unreadable,
            _ => Controller != null && LinkableLocations.AllowsBridge(Item) && LinkableLocations.AllowsController(Controller)
                ? NetworkBridgeStatus.Linked
                : NetworkBridgeStatus.Unreachable
        };
        return !ReferenceEquals(connected, IsActive ? Controller : null);
    }
}
