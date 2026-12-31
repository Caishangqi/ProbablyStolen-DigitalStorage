using System;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed class ControllerItem
{
    internal const string ItemId = "digital_storage.storage_network_controller";
    internal const string SpriteKey = "controller";
    internal const int Width = 2;
    internal const int Height = 3;
    internal const string NameKey = "controller_name";
    internal const string DescriptionKey = "controller_desc";
    private readonly ItemAppearance _appearance;
    private readonly MachineContentWindow _windows;
    private readonly Func<ControllerWindow> _createWindow;
    private readonly ModText _text;

    internal ControllerItem(ItemAppearance appearance, MachineContentWindow windows, ModText text, Func<ControllerWindow> createWindow)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _appearance = appearance;
        _windows = windows;
        _createWindow = createWindow ?? throw new ArgumentNullException(nameof(createWindow));
    }

    internal GameItem Create()
    {
        _appearance.EnsureReady(SpriteKey);
        var item = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            _appearance.Apply(item, SpriteKey, Width, Height);
            _windows.Attach(item, acceptsBattery: true, consumesNetworkPower: true);
            _createWindow().Attach(item);
            NetworkBridgeItem.AcceptLinks(item, _text);
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }
}
