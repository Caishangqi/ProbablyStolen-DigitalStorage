using System.Globalization;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed partial class NetworkBridgeItem
{
    internal const string ItemId = "digital_storage.network_bridge";

    /// <summary>Holds the format version and the unique id of the linked controller, as <c>1:1234</c>.</summary>
    internal const string LinkTargetTag = "digital_storage.network_bridge.link_target";
    private const string FormatPrefix = "1:";

    internal enum LinkRecord
    {
        None,
        Unreadable,
        Valid
    }

    internal static LinkRecord GetLinkTarget(GameItem bridge, out int controllerId)
    {
        controllerId = 0;
        if (!bridge.IsTag(LinkTargetTag)) return LinkRecord.None;
        var text = bridge.GetTagReadonly(LinkTargetTag).GetString() ?? string.Empty;
        if (text.StartsWith(FormatPrefix, System.StringComparison.Ordinal) &&
            int.TryParse(text.Substring(FormatPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
        {
            controllerId = id;
            return LinkRecord.Valid;
        }

        return LinkRecord.Unreadable;
    }

    /// <summary>
    /// Shows the native menu entry only while there is a link to remove. Loading replaces the factory's tags with the
    /// saved ones, so this runs again whenever the bridge enters an inventory or finishes loading.
    /// </summary>
    internal static void SyncMenu(GameItem bridge)
    {
        var linked = GetLinkTarget(bridge, out _) != LinkRecord.None;
        if (bridge.IsTag(GeneralHelper.CONFIGURE_TAG) == linked) return;
        if (linked) bridge.ModifyTag(GeneralHelper.CONFIGURE_TAG, state => state.Enable());
        else bridge.DisableTag(GeneralHelper.CONFIGURE_TAG);
    }

    internal sealed class LinkableHandler : IGridLinkableHandler
    {
        internal static readonly LinkableHandler Instance = new();

        public bool CanLink(GameItem item, GameItem controller) => !SaveManager.IsDecoding &&
            item?.identifier == ItemId && controller?.identifier == ControllerItem.ItemId &&
            GeneralHelper.IsItemOwned(item) && GeneralHelper.IsItemOwned(controller) &&
            NativeNetworkScanner.CanAccessGrid(item) && NativeNetworkScanner.CanAccessGrid(controller);

        public void Link(GameItem item, GameItem controller)
        {
            if (!CanLink(item, controller) || controller.GetUniqueID() is not (> 0 and var id)) return;
            if (GetLinkTarget(item, out var current) == LinkRecord.Valid && current == id) return;
            var text = FormatPrefix + id.ToString(CultureInfo.InvariantCulture);
            item.ModifyTag(LinkTargetTag, state => state.Enable().SetString(text));
            SyncMenu(item);
        }

        public void Unlink(GameItem item)
        {
            if (item?.identifier != ItemId || !item.IsTag(LinkTargetTag)) return;
            // A disabled tag that keeps its text still counts in the item's identity, so it would not merge with a new bridge.
            item.ModifyTag(LinkTargetTag, state => state.SetString(string.Empty).Disable());
            SyncMenu(item);
        }
    }
}
