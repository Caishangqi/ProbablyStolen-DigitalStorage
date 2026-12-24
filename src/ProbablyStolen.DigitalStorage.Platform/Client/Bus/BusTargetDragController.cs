using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Links a slot by dragging its target button onto a grid. While dragging, every visible grid that may be linked shows
/// the native blue range. Under the pointer, green marks a place whose items would be linked, cyan a container or slot
/// whose liquid would be, and red one that cannot be linked; a line beside the pointer says the same in words. Right
/// click or Esc cancels; the old link changes only on a successful drop.
/// </summary>
internal sealed class BusTargetDragController : IDisposable
{
    private const float GhostSize = 32f;
    private const float HintWidth = 260f;
    private static readonly Color FluidTint = new(0.25f, 0.85f, 1f);
    private readonly IOBusWindow _owner;
    private readonly Action<BusLinkPlan> _link;
    private readonly Action<string> _refuse;
    private readonly Dictionary<GameInventory, NativeHighlightView> _candidates = new();
    private readonly NativeHighlightView _hover = new();
    private Image? _ghost;
    private UiText? _hint;
    private GameInventory? _hovered;
    private GameItem? _hoveredItem;
    private long _sourceRevision;

    internal BusTargetDragController(IOBusWindow owner, Action<BusLinkPlan> link, Action<string> refuse)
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
        _sourceRevision = _owner.Resolver.InventoryPolicyRevision;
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

        var revision = _owner.Resolver.InventoryPolicyRevision;
        var sourcesChanged = revision != _sourceRevision;

        var mouse = (Vector2)Input.mousePosition;
        var pointer = new PointerPoint(mouse.x, mouse.y);
        MoveGhost(mouse);
        var (grid, item) = BusDropClassifier.Classify(pointer, _owner.CustomWindow.root.transform, _ghost?.transform);
        if (sourcesChanged || !ReferenceEquals(grid, _hovered) || !ReferenceEquals(item, _hoveredItem))
        {
            var previous = _hovered;
            _hover.Hide();
            _hovered = grid;
            _hoveredItem = item;
            if (sourcesChanged)
            {
                _sourceRevision = revision;
                ClearCandidates();
                ShowCandidates();
            }
            else if (!ReferenceEquals(previous, grid))
            {
                if (previous != null && _candidates.TryGetValue(previous, out var blue))
                    blue.ShowWhole(previous, RenderHandler.BackgroundColor.Blue);
                if (grid != null && _candidates.TryGetValue(grid, out var candidate)) candidate.Hide();
            }

            ShowHovered(grid, item);
        }
        else _hover.RetryIncompleteHighlight();

        if (Input.GetMouseButton(0)) return;
        End();
        if (grid == null)
        {
            _refuse("bus_refuse_no_grid");
            return;
        }

        if (_owner.Resolver.TryPlanLink(grid, item, _owner.Kind, out var plan, out var refusal)) _link(plan);
        else _refuse(refusal ?? "bus_refuse_not_grid");
    }

    private void ShowHovered(GameInventory? grid, GameItem? item)
    {
        if (grid == null)
        {
            _hint?.SetVisible(false);
            return;
        }

        var allowed = _owner.Resolver.TryPlanLink(grid, item, _owner.Kind, out var plan, out var refusal);
        if (!allowed) _hover.ShowWhole(grid, RenderHandler.BackgroundColor.Red);
        else if (plan.Content == BusSlotContent.Items) _hover.ShowWhole(grid, RenderHandler.BackgroundColor.Green);
        else if (plan.Container is GameItemElement container) _hover.ShowTinted(container, FluidTint);
        else _hover.ShowTinted(grid, FluidTint);
        if (_hint == null) return;
        _hint.SetText(!allowed ? _owner.Text.Get(refusal ?? "bus_refuse_not_grid")
            : _owner.Text.Get(plan.Content == BusSlotContent.Items ? "bus_link_items"
                : plan.Container != null ? "bus_link_container" : "bus_link_fluid_slot"));
        _hint.SetVisible(true);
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
        _hoveredItem = null;
        _hint = null;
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
        foreach (var grid in VisibleInventoryScanner.EnumerateVisible(_owner.Resolver.Registry))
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
            _ghost = UiComponentFactory.CreateImage("bus_target_ghost").Image;
            _ghost.transform.SetParent(root, false);
            _ghost.sprite = _owner.ButtonIcons.Get("button_bus_target");
            _ghost.raycastTarget = false;
            _ghost.preserveAspect = true;
            _ghost.rectTransform.sizeDelta = new Vector2(GhostSize, GhostSize);
            _ghost.rectTransform.SetAsLastSibling();
            _hint = CreateHint(_ghost.rectTransform);
        }

        var canvas = root.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, mouse, camera, out var local))
            _ghost.rectTransform.localPosition = local;
    }

    private UiText CreateHint(RectTransform ghost)
    {
        var holder = UiComponentFactory.CreateRect("bus_target_hint");
        holder.SetParent(ghost, false);
        holder.anchorMin = holder.anchorMax = new Vector2(1f, 0.5f);
        holder.pivot = new Vector2(0f, 0.5f);
        holder.anchoredPosition = new Vector2(6f, 0f);
        holder.sizeDelta = new Vector2(HintWidth, GhostSize);
        // Text under the pointer must not become the drop target.
        var group = holder.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        var label = new UiComposition(_owner.CustomWindow, holder).AddLabel(string.Empty);
        label.Rect.anchorMin = Vector2.zero;
        label.Rect.anchorMax = Vector2.one;
        label.Rect.offsetMin = label.Rect.offsetMax = Vector2.zero;
        if (label.Text != null)
        {
            label.Text.alignment = TextAlignmentOptions.MidlineLeft;
            label.Text.enableWordWrapping = true;
            label.Text.raycastTarget = false;
        }

        label.SetVisible(false);
        return label;
    }
}
