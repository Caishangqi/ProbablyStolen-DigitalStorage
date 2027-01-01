using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Client.Bridge;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The network bridge: a 2 × 2 network machine. Dropping it on a controller links it, and its right click menu removes the
/// link; its window does both and sets its color.
/// </summary>
internal sealed partial class NetworkBridgeItem
{
    internal const string SpriteKey = "network_bridge";

    /// <summary>The center drawn over the bridge in its color.</summary>
    internal const string OverlaySpriteKey = "network_bridge_overlay";
    internal const int Width = 2;
    internal const int Height = 2;
    internal const string NameKey = "network_bridge_name";
    internal const string DescriptionKey = "network_bridge_desc";
    private readonly ItemAppearance _appearance;
    private readonly GridNetworkPowerCoordinator _network;
    private readonly NativeNetworkEvents _events;
    private readonly Func<NetworkBridgeWindow> _createWindow;

    internal NetworkBridgeItem(ItemAppearance appearance, GridNetworkPowerCoordinator network, NativeNetworkEvents events,
        Func<NetworkBridgeWindow> createWindow)
    {
        _appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _createWindow = createWindow ?? throw new ArgumentNullException(nameof(createWindow));
    }

    internal GameItem Create()
    {
        _appearance.EnsureReady(SpriteKey);
        _appearance.EnsureReady(OverlaySpriteKey);
        var item = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            item.getItemSpriteModifierForItemFunc = Overlay;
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
            // The game opens items that have a native window. This one stays empty and holds no inventory, so it adds
            // nothing to saves; its exact type also keeps the bridge's identity readable for storage.
            item.SetContentWindow(new PixelWindow(true, null, WindowStyle.Machinery));
            _createWindow().Attach(item);
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }

    private List<ItemSpriteModifier> Overlay(GameItem bridge) => new()
    {
        new ItemSpriteModifier(_appearance.Sprite(OverlaySpriteKey), Vector2.zero, color: RgbTint.Of(GetColor(bridge).Rgb))
    };
}
