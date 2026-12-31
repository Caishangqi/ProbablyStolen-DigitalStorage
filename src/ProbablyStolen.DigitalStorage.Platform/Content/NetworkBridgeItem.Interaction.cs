using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed partial class NetworkBridgeItem
{
    internal static void AcceptLinks(GameItem controller, ModText text)
    {
        // The rules sit on the controller: an item with target rules of its own is not stored when dropped on a terminal.
        controller.mayItemTargetThisFunc += LinkableHandler.Instance.CanLink;
        controller.canItemTargetThisFunc += LinkableHandler.Instance.CanLink;
        controller.onItemTargetThisFunc += (source, target) =>
        {
            if (!LinkableHandler.Instance.CanLink(source, target)) return;
            LinkableHandler.Instance.Link(source, target);
            if (GetLinkTarget(source, out var id) == LinkRecord.Valid && id == target.uniqueId)
                StoreUIManager.Instance?.Notify(text.Get("network_bridge_linked_notice", id));
        };
    }

    internal static void UnlinkFromMenu(GameItem bridge)
    {
        if (GeneralHelper.IsItemOwned(bridge)) LinkableHandler.Instance.Unlink(bridge);
    }
}
