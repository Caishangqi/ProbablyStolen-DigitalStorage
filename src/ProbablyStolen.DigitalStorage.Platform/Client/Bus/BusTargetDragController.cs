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
    private readonly ImportBusWindow _owner;
    private readonly Action<BusTargetKey, string> _link;
    private readonly Action<string> _refuse;
    private readonly List<NativeHighlightView> _candidates = new();
    private readonly NativeHighlightView _hover = new();
    private Image? _ghost;
    private GameInventory? _hovered;

    internal BusTargetDragController(ImportBusWindow owner, Action<BusTargetKey, string> link, Action<string> refuse)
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

        var mouse = (Vector2)Input.mousePosition;
        var pointer = new PointerPoint(mouse.x, mouse.y);
        MoveGhost(mouse);
        var grid = BusDropClassifier.Classify(pointer, _owner.CustomWindow.root.transform, _ghost?.transform);
        if (!ReferenceEquals(grid, _hovered))
        {
            _hovered = grid;
            if (grid == null) _hover.Hide();
            else _hover.ShowWhole(grid, _owner.Resolver.TryCreateKey(grid, out _, out _)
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

        if (_owner.Resolver.TryCreateKey(grid, out var key, out var refusal)) _link(key, _owner.Resolver.Path(grid));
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
        foreach (var view in _candidates) view.Dispose();
        _candidates.Clear();
        if (_ghost != null) UnityEngine.Object.Destroy(_ghost.gameObject);
        _ghost = null;
    }

    private void ShowCandidates()
    {
        foreach (var grid in VisibleGrids())
        {
            if (!_owner.Resolver.TryCreateKey(grid, out _, out _)) continue;
            var view = new NativeHighlightView();
            view.ShowWhole(grid, RenderHandler.BackgroundColor.Blue);
            _candidates.Add(view);
        }
    }

    // The shop grids and the grids of every open item window; closed containers are linked by opening them first.
    private static IEnumerable<GameInventory> VisibleGrids()
    {
        var store = EmporiumEntry.Instance;
        if (store != null)
            foreach (var grid in new GameInventory?[] { store.invElement, store.backInvinvElement, store.showcaseElement })
                if (grid != null && IsVisible(grid)) yield return grid;
        if (!PlayerStore.HasInstance) yield break;
        foreach (var item in PlayerStore.Instance.FindAllItem())
        {
            if (item?.contentWindow == null || !item.contentWindow.IsVisible()) continue;
            foreach (var grid in BusTargetResolver.OwnGrids(item))
                if (IsVisible(grid)) yield return grid;
        }
    }

    private static bool IsVisible(GameInventory grid) =>
        grid is PixelElement element && element.handler != null && element.handler.gameObject.activeInHierarchy;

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
