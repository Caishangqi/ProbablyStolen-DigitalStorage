using System;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The network bridge: a 2 × 2 network machine without a window. Dropping it on a controller links it, and its right
/// click menu removes the link.
/// </summary>
internal sealed partial class NetworkBridgeItem
{
    internal const string SpriteKey = "network_bridge";
    internal const int Width = 2;
    internal const int Height = 2;
    internal const string NameKey = "network_bridge_name";
    internal const string DescriptionKey = "network_bridge_desc";
    private readonly ItemAppearance _appearance;
    private readonly GridNetworkPowerCoordinator _network;
    private readonly NativeNetworkEvents _events;

    internal NetworkBridgeItem(ItemAppearance appearance, GridNetworkPowerCoordinator network, NativeNetworkEvents events)
    {
        _appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _events = events ?? throw new ArgumentNullException(nameof(events));
    }

    internal GameItem Create()
    {
        _appearance.EnsureReady(SpriteKey);
        var item = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            _appearance.Apply(item, SpriteKey, Width, Height);
            // Classified like vanilla machines: no nesting in containers, counted as machinery when bought.
            item.SetGameItemType("MACHINE");
            item.mayStackItemFunc = (_, _) => false;
            item.maxSlotAmountItemFunc = (_, _, _) => 1;
            _network.TrackMachine(item);
            _events.AttachMachine(item);
            item.onSlotAddItemFunc += (bridge, _, _) => SyncMenu(bridge);
            item.onLoaded += SyncMenu;
            item.onConfigureSlotItemFunc = (bridge, _, _) => UnlinkFromMenu(bridge);
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }
}
