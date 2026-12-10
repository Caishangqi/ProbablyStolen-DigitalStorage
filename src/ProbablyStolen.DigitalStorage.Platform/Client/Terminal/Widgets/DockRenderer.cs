using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

internal sealed class DockRenderer
{
    private readonly UiSurface _window;
    private readonly UiDockSnapshot _model;
    private readonly RectTransform _root;
    private readonly RectTransform _rail;
    private readonly UiStaging _staging;
    private readonly FlyoutRenderer _flyout;
    private readonly bool _left;
    private RectTransform? _panel;
    private RectTransform? _trigger;

    internal DockRenderer(UiSurface window, ModText text, ButtonIcons icons, UiMetricsSnapshot slots,
        UiDockSnapshot model, Action<string> press)
    {
        _window = window;
        _model = model;
        _left = model.Side == TerminalRailSide.Left;
        _root = UiComponentFactory.CreateRect(_left ? "dock_left" : "dock_right");
        _staging = new UiStaging(_root.gameObject);
        _flyout = new FlyoutRenderer(window, text, icons, slots, model.Side);
        try
        {
            _root.SetParent(window.Rect, false);
            window.AnchorDock(_root, _left);
            _root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            AddColumn(_root);
            var fitter = _root.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            window.Shield(_root, _left ? "dock_input_shield" : "dock_right_input_shield");
            _rail = UiComponentFactory.CreateRect("rail");
            _rail.SetParent(_root, false);
            AddColumn(_rail);
            _root.gameObject.SetActive(model.Entries.Count > 0);
            if (model.Entries.Count == 0) return;

            _panel = window.Panel(_rail, TerminalWindowMetrics.GetDockWidth(slots), -1f, TextAnchor.UpperCenter,
                TerminalWindowMetrics.DockPadding, TerminalWindowMetrics.DockSpacing).Rect;
            var header = window.Header(_panel, text.Get(model.TitleKey));
            TerminalControls.SetSize(header, TerminalWindowMetrics.GetDockButton(slots), 18f);
            if (header.Text != null)
            {
                header.Text.fontSize = 12f;
                header.Text.alignment = TextAlignmentOptions.Center;
                header.Text.overflowMode = TextOverflowModes.Ellipsis;
            }
            foreach (var state in model.Entries)
            {
                var button = UiIconButton.Add(window, _panel, text, icons, slots, state, () => press(state.Id));
                if (state.Id == model.Flyout?.Identity.TriggerId) _trigger = button.Rect;
            }
        }
        catch
        {
            Release();
            throw;
        }
    }

    internal UiDockSnapshot Model => _model;
    internal int FlyoutPage => _flyout.Page;
    internal bool HasFlyout => _flyout.IsShown;
    internal bool ViewportChanged => _trigger != null && _flyout.ViewportChanged;

    internal bool ContainsFlyoutOrTrigger(Transform? target) => target != null &&
        (_flyout.Contains(target) || _trigger != null && target.IsChildOf(_trigger));

    internal void Anchor() => _window.AnchorDock(_root, _left);

    internal void Layout(bool fit)
    {
        Anchor();
        if (_panel == null) return;
        if (fit) LayoutRebuilder.ForceRebuildLayoutImmediate(_root);
        _window.KeepDockVisible(_root, _left);
    }

    internal void PrepareFlyout(int page, Action<string> select, Action<int> changePage)
    {
        if (_trigger == null || _panel == null || _model.Flyout is not { } flyout) return;
        _flyout.Show(_trigger, _panel, flyout.Layout, flyout.Entries, page, select, changePage);
    }

    internal void Publish()
    {
        _staging.Show();
        _flyout.Publish();
    }

    internal void Hide()
    {
        _staging.Hide();
        _flyout.Conceal();
    }

    internal void CloseFlyout() => _flyout.Hide();

    internal void Release()
    {
        _flyout.Hide();
        if (_root != null) UiStaging.Destroy(_root.gameObject);
    }

    private static void AddColumn(RectTransform root)
    {
        var layout = root.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
    }
}
