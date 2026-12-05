using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// Turns the pointer over the category list into selection gestures, wheel scrolling and hovers. Presses are polled
/// rather than received as events because the rows are buttons that would take the press, and because a press started
/// here stays with the column until release wherever the pointer goes.
/// </summary>
internal sealed class CategoryColumnInput : MonoBehaviour, IScrollHandler
{
    private const float EdgeScrollSeconds = 0.1f;
    private RectTransform? _rows;
    private Transform? _column;
    private CategoryColumnModel? _model;
    private CategorySelection? _selection;
    private Action? _selectionChanged;
    private Action? _redraw;
    private Action<int?>? _hover;
    private int _button = -1;
    private float _nextEdgeScroll;

    /// <summary>Gets whether a press started on the column is held.</summary>
    internal bool IsHeld => _button >= 0;

    internal void Initialize(RectTransform rows, Transform column, CategoryColumnModel model, CategorySelection selection,
        Action selectionChanged, Action redraw, Action<int?> hover)
    {
        _rows = rows;
        _column = column;
        _model = model;
        _selection = selection;
        _selectionChanged = selectionChanged;
        _redraw = redraw;
        _hover = hover;
    }

    public void OnScroll(PointerEventData eventData)
    {
        // Used even at either end, so the wheel never reaches the grid or the window behind.
        eventData.Use();
        if (_model == null || eventData.scrollDelta.y == 0f) return;
        if (!_model.Scroll(eventData.scrollDelta.y > 0f ? -1 : 1)) return;
        if (IsHeld) DragTo(LocalY(Input.mousePosition, EventCamera()));
        _redraw?.Invoke();
    }

    private void Update()
    {
        if (_model == null || _selection == null) return;
        var point = (Vector2)Input.mousePosition;
        var camera = EventCamera();
        var localY = LocalY(point, camera);
        if (IsHeld)
        {
            _hover?.Invoke(null);
            Hold(localY);
            return;
        }

        var row = IsOver(point, camera) ? _model.RowAt(localY) : null;
        _hover?.Invoke(row);
        if (row is not { } pressed) return;
        if (Input.GetMouseButtonDown(0))
        {
            _selection.PressLeft(pressed);
            _button = 0;
        }
        else if (Input.GetMouseButtonDown(1))
        {
            _selection.PressRight(pressed, Time.unscaledTime);
            _button = 1;
        }

        if (!IsHeld) return;
        _hover?.Invoke(null);
        _nextEdgeScroll = Time.unscaledTime + EdgeScrollSeconds;
    }

    private void OnDisable()
    {
        _hover?.Invoke(null);
        if (!IsHeld) return;
        _button = -1;
        _selection?.Cancel();
        _redraw?.Invoke();
    }

    private void Hold(float localY)
    {
        if (!Input.GetMouseButton(_button))
        {
            _button = -1;
            if (_selection!.Release()) _selectionChanged?.Invoke();
            else _redraw?.Invoke();
            return;
        }

        var moved = DragTo(localY);
        if (_selection!.Band != null && _model!.EdgeDirection(localY) is var direction and not 0 &&
            Time.unscaledTime >= _nextEdgeScroll)
        {
            _nextEdgeScroll = Time.unscaledTime + EdgeScrollSeconds;
            if (_model.Scroll(direction))
            {
                DragTo(localY);
                moved = true;
            }
        }

        if (moved) _redraw?.Invoke();
    }

    private bool DragTo(float localY) => _model!.DragRowAt(localY) is { } row && _selection!.DragTo(row);

    /// <summary>Gets the distance below the list's top edge; negative above it.</summary>
    private float LocalY(Vector2 point, Camera? camera) =>
        _rows != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(_rows, point, camera, out var local)
            ? _rows.rect.yMax - local.y
            : float.NaN;

    /// <summary>Whether the pointer is over the list and nothing else, such as a popup, lies above the column there.</summary>
    private bool IsOver(Vector2 point, Camera? camera)
    {
        if (_rows == null || _column == null || EventSystem.current == null ||
            !RectTransformUtility.RectangleContainsScreenPoint(_rows, point, camera)) return false;
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
        return hits.Count > 0 && hits[0].gameObject != null && hits[0].gameObject.transform.IsChildOf(_column);
    }

    private Camera? EventCamera()
    {
        var canvas = GetComponentInParent<Canvas>();
        return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }
}
