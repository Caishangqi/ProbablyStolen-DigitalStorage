using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>Draws one rail. Its buttons dispatch through the presentation that currently owns it.</summary>
internal sealed class DockRenderer
{
    private readonly UiSurface _window;
    private readonly UiDockSnapshot _model;
    private readonly RectTransform _root;
    private readonly UiStaging _staging;
    private readonly bool _left;
    private readonly (int Button, int Icon) _size;
    private readonly string _locale;
    private readonly Dictionary<string, RectTransform> _buttons = new(StringComparer.Ordinal);
    private Action<string>? _press;

    internal DockRenderer(UiSurface window, ModText text, ButtonIcons icons, UiMetricsSnapshot slots,
        UiDockSnapshot model, string locale)
    {
        _window = window;
        _model = model;
        _left = model.Side == TerminalRailSide.Left;
        _size = (slots.DockButtonPixels, slots.DockIconPixels);
        _locale = locale;
        _root = UiComponentFactory.CreateRect(_left ? "dock_left" : "dock_right");
        _staging = new UiStaging(_root.gameObject);
        try
        {
            _root.SetParent(window.Rect, false);
            window.AnchorDock(_root, _left);
            _root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            AddColumn(_root);
            var fitter = _root.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            window.Shield(_root, _left ? "dock_input_shield" : "dock_right_input_shield");
            if (model.Entries.Count == 0)
            {
                _root.gameObject.SetActive(false);
                return;
            }

            var rail = UiComponentFactory.CreateRect("rail", _root);
            AddColumn(rail);
            Panel = window.Panel(rail, TerminalWindowMetrics.GetDockWidth(slots), -1f, TextAnchor.UpperCenter,
                TerminalWindowMetrics.DockPadding, TerminalWindowMetrics.DockSpacing).Rect;
            var header = window.Header(Panel, text.Get(model.TitleKey));
            TerminalControls.SetSize(header, TerminalWindowMetrics.GetDockButton(slots), 18f);
            if (header.Text != null)
            {
                header.Text.fontSize = 12f;
                header.Text.alignment = TextAlignmentOptions.Center;
                header.Text.overflowMode = TextOverflowModes.Ellipsis;
            }
            foreach (var state in model.Entries)
            {
                var button = UiIconButton.Add(window, Panel, text, icons, slots, state, () => _press?.Invoke(state.Id));
                _buttons.Add(state.Id, button.Rect);
            }
        }
        catch
        {
            Release();
            throw;
        }
    }

    internal TerminalRailSide Side => _model.Side;
    internal RectTransform? Panel { get; }
    internal bool Cacheable { get; set; }
    internal bool IsAlive => _root != null;

    internal bool Matches(UiSurface window, UiMetricsSnapshot slots, UiDockSnapshot model, string locale) =>
        IsAlive && _window.Rect == window.Rect && _size == (slots.DockButtonPixels, slots.DockIconPixels) &&
        _locale == locale && _model.SameRail(model);

    internal RectTransform? Button(string id) => _buttons.TryGetValue(id, out var button) ? button : null;

    internal void Anchor() => _window.AnchorDock(_root, _left);

    internal void Layout(bool fit)
    {
        Anchor();
        if (Panel == null) return;
        if (fit) LayoutRebuilder.ForceRebuildLayoutImmediate(_root);
        _window.KeepDockVisible(_root, _left);
    }

    internal void Stage()
    {
        if (Panel != null) _root.gameObject.SetActive(true);
    }

    internal void Publish(Action<string> press)
    {
        _press = press;
        _staging.Show();
    }

    internal void Hide()
    {
        _press = null;
        _staging.Hide();
    }

    internal void Park()
    {
        Hide();
        _root.gameObject.SetActive(false);
    }

    internal void Release()
    {
        _press = null;
        if (IsAlive) UiStaging.Destroy(_root.gameObject);
    }

    private static void AddColumn(RectTransform rect)
    {
        var layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
    }
}
