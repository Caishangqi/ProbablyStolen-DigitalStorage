using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Pathing;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Network;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Highlight;

/// <summary>
/// Highlights the other end of a wireless link while the player hovers a bridge or controller, and every controller
/// of the network when they conflict. A machine inside a closed container is shown by the nearest visible item around it.
/// </summary>
internal sealed class NetworkLinkHighlighter : INativeTooltipContributor, IDisposable
{
    private static readonly Identifier ContributorId = new("digital_storage", "network_link_highlight");
    private readonly NativeNetworkScanner _scanner;
    private readonly Action<Exception> _report;
    private readonly List<NativeHighlightView> _views = new();
    private readonly List<GameItemElement> _visible = new();
    private GameItem? _hovered;
    private IReadOnlyList<GameItem> _targets = Array.Empty<GameItem>();
    private bool _conflict;
    private long _revision = -1;
    private bool _failed;

    internal NetworkLinkHighlighter(NativeNetworkScanner scanner, Action<Exception> report)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _report = report ?? throw new ArgumentNullException(nameof(report));
    }

    public Identifier Identity => ContributorId;

    /// <summary>Starts highlighting: the game builds a tooltip as soon as an item is hovered.</summary>
    public void Append(NativeTooltipContext context)
    {
        if (_failed || ReferenceEquals(_hovered, context.Item) ||
            context.Item.identifier is not (NetworkBridgeItem.ItemId or ControllerItem.ItemId)) return;
        _hovered = context.Item;
        _revision = -1;
    }

    internal void OnFrame()
    {
        if (_hovered == null) return;
        try { Refresh(_hovered); }
        catch (Exception error)
        {
            _failed = true;
            Hide();
            _report(error);
        }
    }

    internal void Hide()
    {
        _hovered = null;
        _targets = Array.Empty<GameItem>();
        foreach (var view in _views) view.Hide();
    }

    public void Dispose() => Hide();

    private void Refresh(GameItem hovered)
    {
        if (SaveManager.IsDecoding || !NativeNetworkScanner.CanAccessGrid(hovered) ||
            !ReferenceEquals(RenderHandler.RaycastElement<GameItem>(Input.mousePosition), hovered))
        {
            Hide();
            return;
        }

        var revision = _scanner.TopologyRevision;
        if (revision != _revision)
        {
            _revision = revision;
            ReadTargets(hovered);
        }

        _visible.Clear();
        foreach (var target in _targets)
            if (VisibleInventoryScanner.NearestVisible(target) is { } element && !_visible.Contains(element)) _visible.Add(element);
        while (_views.Count < _visible.Count) _views.Add(new NativeHighlightView());
        for (var index = 0; index < _views.Count; index++)
        {
            if (index >= _visible.Count)
            {
                _views[index].Hide();
                continue;
            }

            _views[index].Show(_visible[index], _conflict ? RenderHandler.BackgroundColor.Red : RenderHandler.BackgroundColor.Green);
            _views[index].RetryIncompleteHighlight();
        }
    }

    private void ReadTargets(GameItem hovered)
    {
        var snapshot = _scanner.Capture(hovered);
        var grid = snapshot.FindGrid(hovered);
        _conflict = grid.GetPathingService().GetControllerState() == ControllerState.ControllerConflict;
        // Red marks the controllers to separate; a bridge in the same color would look like part of the problem.
        _targets = _conflict
            ? grid.Nodes.Where(node => node.Kind == GridNodeKind.Controller).Select(snapshot.FindMachine)
                .Where(machine => !ReferenceEquals(machine, hovered)).ToArray()
            : _scanner.ConnectedMachines(hovered);
    }
}
