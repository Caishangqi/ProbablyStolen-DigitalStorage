using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Drag;

/// <summary>
/// Drags from a machine window's target button to what the machine should link to. The candidates on screen stay
/// highlighted, the pointer highlights what a drop would do and a line beside it says the same in words. Right click or
/// Esc cancels; the old link changes only on a successful drop.
/// </summary>
internal sealed class TargetDragController<TCandidate> : IDisposable where TCandidate : class
{
    private const float GhostSize = 32f;
    private const float HintWidth = 260f;
    private readonly TerminalWindowHost _owner;
    private readonly ITargetDragRules<TCandidate> _rules;
    private readonly Dictionary<TCandidate, NativeHighlightView> _candidates = new();
    private readonly NativeHighlightView _hover = new();
    private Image? _ghost;
    private UiText? _hint;
    private GameInventory? _hovered;
    private GameItem? _hoveredItem;
    private long _sourceRevision;

    internal TargetDragController(TerminalWindowHost owner, ITargetDragRules<TCandidate> rules)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
    }

    internal bool IsDragging { get; private set; }

    internal void Begin()
    {
        if (IsDragging) return;
        IsDragging = true;
        _sourceRevision = _rules.Revision;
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

        var revision = _rules.Revision;
        var sourcesChanged = revision != _sourceRevision;

        var mouse = (Vector2)Input.mousePosition;
        var pointer = new PointerPoint(mouse.x, mouse.y);
        MoveGhost(mouse);
        var (grid, item) = BusDropClassifier.Classify(pointer, _owner.CustomWindow.root.transform, _ghost?.transform);
        if (sourcesChanged || !ReferenceEquals(grid, _hovered) || !ReferenceEquals(item, _hoveredItem))
        {
            var previous = _rules.CandidateAt(_hovered, _hoveredItem);
            var candidate = _rules.CandidateAt(grid, item);
            _hover.Hide();
            _hovered = grid;
            _hoveredItem = item;
            if (sourcesChanged)
            {
                _sourceRevision = revision;
                ClearCandidates();
                ShowCandidates();
            }
            else if (!ReferenceEquals(previous, candidate))
            {
                if (previous != null && _candidates.TryGetValue(previous, out var left)) _rules.ShowCandidate(left, previous);
                if (candidate != null && _candidates.TryGetValue(candidate, out var entered)) entered.Hide();
            }

            var hint = _rules.ShowHovered(_hover, grid, item);
            if (hint != null) _hint?.SetText(hint);
            _hint?.SetVisible(hint != null);
        }
        else _hover.RetryIncompleteHighlight();

        if (Input.GetMouseButton(0)) return;
        End();
        _rules.Drop(grid, item);
    }

    /// <summary>Cancels a drag; the old link stays.</summary>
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
        var hovered = _rules.CandidateAt(_hovered, _hoveredItem);
        foreach (var candidate in _rules.FindCandidates())
        {
            var view = new NativeHighlightView();
            if (!ReferenceEquals(candidate, hovered)) _rules.ShowCandidate(view, candidate);
            _candidates.Add(candidate, view);
        }
    }

    private void MoveGhost(Vector2 mouse)
    {
        var root = _owner.CustomWindow.Rect.root as RectTransform ?? _owner.CustomWindow.Rect;
        if (_ghost == null)
        {
            _ghost = UiComponentFactory.CreateImage("target_drag_ghost").Image;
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
        var holder = UiComponentFactory.CreateRect("target_drag_hint");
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
