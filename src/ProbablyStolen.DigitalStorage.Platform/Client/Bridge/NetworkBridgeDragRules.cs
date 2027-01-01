using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bridge;

/// <summary>
/// Links a bridge to a controller. Every controller on screen that may be linked shows the native blue range; the item
/// under the pointer turns green when it is one of them and red otherwise.
/// </summary>
internal sealed class NetworkBridgeDragRules : ITargetDragRules<GameItemElement>
{
    private readonly NetworkBridgeWindow _owner;
    private readonly Action<string?> _showHovered;
    private readonly Action<string> _refuse;

    internal NetworkBridgeDragRules(NetworkBridgeWindow owner, Action<string?> showHovered, Action<string> refuse)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _showHovered = showHovered ?? throw new ArgumentNullException(nameof(showHovered));
        _refuse = refuse ?? throw new ArgumentNullException(nameof(refuse));
    }

    public long Revision => _owner.TopologyRevision;

    public IEnumerable<GameItemElement> FindCandidates() => !PlayerStore.HasInstance
        ? Array.Empty<GameItemElement>()
        : StoredScans.Placed(PlayerStore.Instance).OfType<GameItemElement>()
            .Where(item => _owner.CanLink(item) && VisibleInventoryScanner.IsVisible(item.parentInventory));

    public GameItemElement? CandidateAt(GameInventory? grid, GameItem? item) => item as GameItemElement;

    public void ShowCandidate(NativeHighlightView view, GameItemElement candidate) =>
        view.Show(candidate, RenderHandler.BackgroundColor.Blue);

    public string? ShowHovered(NativeHighlightView view, GameInventory? grid, GameItem? item)
    {
        if (item is not GameItemElement element)
        {
            _showHovered(null);
            return null;
        }

        var allowed = _owner.CanLink(element);
        view.Show(element, allowed ? RenderHandler.BackgroundColor.Green : RenderHandler.BackgroundColor.Red);
        var notice = allowed ? "network_bridge_link_drop" : RefusalOf(element);
        _showHovered(notice);
        return _owner.Text.Get(notice);
    }

    public void Drop(GameInventory? grid, GameItem? item)
    {
        if (!_owner.CanLink(item)) _refuse(RefusalOf(item));
        else _owner.Link(item!);
    }

    private static string RefusalOf(GameItem? item) => item?.identifier == ControllerItem.ItemId
        ? "network_bridge_refuse_controller" : "network_bridge_refuse_not_controller";
}
