using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>
/// A Machinery flyout beside its dock, its first row level with the trigger. The whole panel shields the window
/// beneath it from the pointer.
/// </summary>
internal sealed class FlyoutRenderer
{
    private const int Padding = TerminalWindowMetrics.DockPadding;
    private const int PanelGap = TerminalWindowMetrics.DockGap;
    private readonly UiSurface _window;
    private readonly ButtonIcons _icons;
    private readonly ModText _text;
    private readonly TerminalRailSide _side;
    private readonly UiMetricsSnapshot _slots;
    private readonly Vector3[] _corners = new Vector3[4];
    private RectTransform? _root;
    private Vector4 _viewport;
    private int _page;
    private UiStaging? _staging;

    internal FlyoutRenderer(UiSurface window, ModText text, ButtonIcons icons, UiMetricsSnapshot slots, TerminalRailSide side)
    {
        _side = side;
        _slots = slots ?? throw new ArgumentNullException(nameof(slots));
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _text = text ?? throw new ArgumentNullException(nameof(text));
    }

    /// <summary>Whether <paramref name="target"/> lies in the shown panel.</summary>
    internal bool Contains(Transform target) => _root != null && target.IsChildOf(_root);

    internal int Page => _page;

    internal bool IsShown => _root != null;

    internal void Publish() => _staging?.Show();

    internal void Conceal() => _staging?.Hide();

    internal bool ViewportChanged => _viewport != ViewportBounds(_window.Rect);

    /// <summary>Shows <paramref name="entries"/> next to <paramref name="trigger"/>, replacing any shown panel.</summary>
    internal bool Show(RectTransform trigger, RectTransform dockPanel, UiActionGroupLayout layout,
        IReadOnlyList<UiDockEntry> entries, int page, Action<string> select, Action<int> changePage)
    {
        ClearRoot();
        if (entries.Count == 0) return false;
        var windowRoot = _window.Rect;
        var side = TerminalWindowMetrics.GetDockButton(_slots);
        trigger.GetWorldCorners(_corners);
        var triggerTop = -windowRoot.InverseTransformPoint(_corners[1]).y / _window.Scale;
        _viewport = ViewportBounds(windowRoot);
        dockPanel.GetWorldCorners(_corners);
        var dockLeft = windowRoot.InverseTransformPoint(_corners[1]).x / _window.Scale;
        var dockRight = windowRoot.InverseTransformPoint(_corners[2]).x / _window.Scale;
        var placed = SelectionPanelLayout.PlaceGroup(entries.Count, _side, layout, side, TerminalWindowMetrics.DockSpacing,
            Padding, dockLeft, dockRight, triggerTop, _viewport.x, _viewport.y, _viewport.z, _viewport.w, PanelGap);
        if (placed == null) return false;
        var (geometry, placement) = placed.Value;

        _root = UiComponentFactory.CreateRect("terminal_flyout");
        _staging = new UiStaging(_root.gameObject);
        _root.SetParent(windowRoot, false);
        _root.SetAsLastSibling();
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
        _root.pivot = new Vector2(0f, 1f);
        _root.sizeDelta = new Vector2(geometry.Width, geometry.Height);
        _root.localPosition = new Vector3(placement.X, -placement.Y, 0f) * _window.Scale;
        _root.localScale = Vector3.one * _window.Scale;
        _root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        _window.Shield(_root, "terminal_flyout_input_shield", flyout: true);

        var panel = _window.Panel(_root, geometry.Width, geometry.Height, TextAnchor.UpperLeft, 0f, 0f).Rect;
        StretchToParent(panel);
        var lastPage = (entries.Count - 1) / geometry.Count;
        _page = Mathf.Clamp(page, 0, lastPage);
        var start = _page * geometry.Count;
        var end = start + Math.Min(geometry.Count, entries.Count - start);
        for (var index = start; index < end; index++)
        {
            var entry = entries[index];
            var button = UiIconButton.Add(_window, panel, _text, _icons, _slots, entry, () => select(entry.Id));
            PlaceButton(button, side, side, geometry.ButtonX(index - start), geometry.ButtonY(index - start));
        }
        if (lastPage > 0) AddPageControls(panel, geometry, lastPage, changePage);
        LayoutRebuilder.ForceRebuildLayoutImmediate(_root);

        return true;
    }

    private void AddPageControls(RectTransform panel, PanelGeometry geometry, int lastPage, Action<int> changePage)
    {
        const int gap = TerminalWindowMetrics.DockSpacing;
        const int height = SelectionPanelLayout.GroupPageControlHeight;
        var width = (geometry.Width - 2 * Padding - gap) / 2f;
        var y = geometry.Height - Padding - height;
        AddControl(ButtonIcons.ToLeft, "terminal_functions_previous_page", Padding, -1, _page > 0);
        AddControl(ButtonIcons.ToRight, "terminal_functions_next_page", Padding + width + gap, 1, _page < lastPage);

        void AddControl(string icon, string tooltip, float x, int step, bool available)
        {
            var control = _window.Button(panel, () => changePage(_page + step));
            var button = UiIconButton.AddIcon(control, _icons, icon, false, width, height, 12f);
            button.SetInteractable(available);
            TerminalTooltipPresenter.SetButtonText(button, _text.Get(tooltip));
            PlaceButton(button, width, height, x, y);
        }
    }

    private static void PlaceButton(UiButton button, float width, float height, float x, float y)
    {
        var rect = button.Root.GetComponent<RectTransform>();
        button.Root.GetComponent<LayoutElement>().ignoreLayout = true;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, -y);
    }

    /// <summary>Removes the panel and resets its page.</summary>
    internal void Hide()
    {
        ClearRoot();
        _page = 0;
    }

    private void ClearRoot()
    {
        if (_root != null)
        {
            _root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(_root.gameObject);
        }

        _root = null;
        _staging = null;
    }

    /// <summary>The viewport edges in window coordinates, with y measured downward.</summary>
    private Vector4 ViewportBounds(RectTransform windowRoot)
    {
        if (_window.Viewport is not { } viewport)
            return new Vector4(float.MinValue, float.MaxValue, float.MinValue, float.MaxValue);
        viewport.GetWorldCorners(_corners);
        var bottomLeft = windowRoot.InverseTransformPoint(_corners[0]);
        var topRight = windowRoot.InverseTransformPoint(_corners[2]);
        return new Vector4(bottomLeft.x, topRight.x, -topRight.y, -bottomLeft.y) / _window.Scale;
    }

    private static void StretchToParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var layout = rect.GetComponent<LayoutElement>();
        if (layout != null) layout.ignoreLayout = true;
    }
}
