using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Supplies the text of the native menu entry that unlinks a bridge.</summary>
public static class NetworkBridgeMenu
{
    internal static ModText? Text { get; set; }

    /// <summary>Gets the entry's text for a bridge, or null to keep the native text of any other item.</summary>
    public static string? Label(GameItem? item) =>
        item?.identifier == NetworkBridgeItem.ItemId ? Text?.Get("network_bridge_unlink") : null;
}
