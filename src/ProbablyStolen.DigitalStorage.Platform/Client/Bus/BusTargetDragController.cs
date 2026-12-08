using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Links a slot by dragging its target button onto a grid. While dragging, every visible grid that may be linked shows
/// the native blue range, and the grid under the pointer shows green when it may be linked and red when not, as the
/// game does for a multi-item drag. Right click or Esc cancels; the old link changes only on a successful drop.
/// </summary>
internal sealed class BusTargetDragController : IDisposable
{
    private const float GhostSize = 32f;
    private readonly IOBusWindow _owner;
    private readonly Action<BusTargetKey, string> _link;
    private readonly Action<string> _refuse;
    private readonly Dictionary<GameInventory, NativeHighlightView> _candidates = new();
    private readonly NativeHighlightView _hover = new();
    private Image? _ghost;
    private GameInventory? _hovered;
    private long _sourceRevision;

    internal BusTargetDragController(IOBusWindow owner, Action<BusTargetKey, string> link, Action<string> refuse)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _refuse = refuse ?? throw new ArgumentNullException(nameof(refuse));
    }

    /// <summary>Gets whether a drag is in progress.</summary>
    internal bool IsDragging { get; private set; }

    /// <summary>Starts a drag from the target button.</summary>
    internal void Begin()
    {
        if (IsDragging) return;
        IsDragging = true;
        _sourceRevision = _owner.Resolver.InventorySourceRevision;
        ShowCandidates();
    }

    /// <summary>Follows the pointer; ends the drag on release, right click or Esc.</summary>
    internal void Update()
    {
        if (!IsDragging) return;
        if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
        {
            Cancel();
            return;
        }

        var revision = _owner.Resolver.InventorySourceRevision;
        var sourcesChanged = revision != _sourceRevision;

        var mouse = (Vector2)Input.mousePosition;
        var pointer = new PointerPoint(mouse.x, mouse.y);
        MoveGhost(mouse);
        var grid = BusDropClassifier.Classify(pointer, _owner.CustomWindow.root.transform, _ghost?.transform,
            _owner.Resolver.Registry, _owner.Kind);
        if (sourcesChanged || !ReferenceEquals(grid, _hovered))
        {
            var previous = _hovered;
            _hover.Hide();
            _hovered = grid;
            if (sourcesChanged)
            {
                _sourceRevision = revision;
                ClearCandidates();
                ShowCandidates();
            }
            else
            {
                if (previous != null && _candidates.TryGetValue(previous, out var blue))
                    blue.ShowWhole(previous, RenderHandler.BackgroundColor.Blue);
                if (grid != null && _candidates.TryGetValue(grid, out var candidate)) candidate.Hide();
            }

            if (grid != null) _hover.ShowWhole(grid, _owner.Resolver.TryCreateKey(grid, _owner.Kind, out _, out _)
                ? RenderHandler.BackgroundColor.Green : RenderHandler.BackgroundColor.Red);
        }
        else _hover.RetryIncompleteHighlight();

        if (Input.GetMouseButton(0)) return;
        End();
        if (grid == null)
        {
            _refuse("bus_refuse_no_grid");
            return;
        }

        if (_owner.Resolver.TryCreateKey(grid, _owner.Kind, out var key, out var refusal)) _link(key, _owner.Resolver.Path(grid));
        else _refuse(refusal ?? "bus_refuse_not_grid");
    }

    /// <summary>Cancels a drag; the slot keeps its link.</summary>
    internal void Cancel()
    {
        if (!IsDragging) return;
        End();
    }

    public void Dispose() => End();

    private void End()
    {
        IsDragging = false;
        _hovered = null;
        _hover.Hide();
        ClearCandidates();
        if (_ghost != null) UnityEngine.Object.Destroy(_ghost.gameObject);
        _ghost = null;
    }

    private void ClearCandidates()
    {
        foreach (var view in _candidates.Values) view.Dispose();
        _candidates.Clear();
    }

    private void ShowCandidates()
    {
        foreach (var grid in VisibleInventoryScanner.EnumerateVisible(_owner.Resolver.Registry, _owner.Kind))
        {
            if (!_owner.Resolver.TryCreateKey(grid, _owner.Kind, out _, out _)) continue;
            var view = new NativeHighlightView();
            if (!ReferenceEquals(grid, _hovered)) view.ShowWhole(grid, RenderHandler.BackgroundColor.Blue);
            _candidates.Add(grid, view);
        }
    }

    private void MoveGhost(Vector2 mouse)
    {
        var root = _owner.CustomWindow.Rect.root as RectTransform ?? _owner.CustomWindow.Rect;
        if (_ghost == null)
        {
            _ghost = new GameObject("bus_target_ghost", typeof(RectTransform)).AddComponent<Image>();
            _ghost.transform.SetParent(root, false);
            _ghost.sprite = _owner.ButtonIcons.Get("button_bus_target");
            _ghost.raycastTarget = false;
            _ghost.preserveAspect = true;
            _ghost.rectTransform.sizeDelta = new Vector2(GhostSize, GhostSize);
            _ghost.rectTransform.SetAsLastSibling();
        }

        var canvas = root.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, mouse, camera, out var local))
            _ghost.rectTransform.localPosition = local;
    }
}
