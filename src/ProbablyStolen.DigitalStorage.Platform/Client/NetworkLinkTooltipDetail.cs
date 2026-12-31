using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The network id on controllers and bridges, the state of a bridge's link, and the ids of all controllers when more
/// than one meets in a network.
/// </summary>
internal sealed class NetworkLinkTooltipDetail : INetworkTooltipDetail
{
    private static readonly Identifier DetailId = new("digital_storage", "network_link");
    private readonly ModText _text;
    private readonly Func<GameItem, NetworkBridge?> _findBridge;
    private readonly Func<GameItem, string> _describeLocation;

    internal NetworkLinkTooltipDetail(ModText text, Func<GameItem, NetworkBridge?> findBridge, Func<GameItem, string> describeLocation)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _findBridge = findBridge ?? throw new ArgumentNullException(nameof(findBridge));
        _describeLocation = describeLocation ?? throw new ArgumentNullException(nameof(describeLocation));
    }

    public Identifier Identity => DetailId;

    public void Append(NativeTooltipContext context, Grid grid)
    {
        if (!context.IsActive) return;
        switch (context.Snapshot.FindNode(context.Item).Kind)
        {
            case GridNodeKind.Controller:
                if (context.Item.uniqueId > 0) context.Builder.Detail(_text.Get("network_id", context.Item.uniqueId));
                break;
            case GridNodeKind.NetworkBridge:
                AppendBridge(context);
                break;
            default:
                return;
        }

        if (grid.ControllerCount < 2 || !context.IsActive) return;
        var ids = grid.Nodes.Where(node => node.Kind == GridNodeKind.Controller)
            .Select(node => context.Snapshot.FindMachine(node).uniqueId).OrderBy(id => id).Select(id => "#" + id);
        context.Builder.Warning(_text.Get("network_conflict_ids", string.Join(", ", ids)));
    }

    private void AppendBridge(NativeTooltipContext context)
    {
        // A bridge that was never placed is not tracked yet, but its saved link can still be shown.
        var bridge = _findBridge(context.Item);
        var record = NetworkBridgeItem.GetLinkTarget(context.Item, out var target);
        if (record == NetworkBridgeItem.LinkRecord.None)
        {
            context.Builder.Hint(_text.Get("network_bridge_link_hint"));
            return;
        }

        if (record == NetworkBridgeItem.LinkRecord.Unreadable)
        {
            context.Builder.Warning(_text.Get("network_bridge_unreadable"));
            return;
        }

        context.Builder.Detail(_text.Get("network_id", target));
        if (bridge?.Controller is { } controller)
            context.Builder.Detail(_text.Get("network_bridge_controller_location", _describeLocation(controller)));
        if (bridge is not { IsActive: true }) context.Builder.Warning(_text.Get("network_bridge_unreachable"));
    }
}
