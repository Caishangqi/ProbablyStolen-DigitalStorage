using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

internal sealed class NativeWindowSurface : UiSurface
{
    private readonly PixelWindow _window;

    internal NativeWindowSurface(PixelWindow window) : base(new UiComponentFactory()) => _window = window;

    internal override RectTransform Rect => _window.rectTransform;
    internal override float Scale => TerminalWindowMetrics.NativeScale;

    internal override void AnchorDock(RectTransform dock, bool left)
    {
        var side = left ? -1 : 1;
        dock.pivot = new Vector2(left ? 1f : 0f, 1f);
        dock.anchorMin = dock.anchorMax = Rect.pivot;
        dock.localPosition = new Vector3((left ? 0 : _window.widthPixels) + side * TerminalWindowMetrics.DockGap * Scale, 0f);
        dock.localScale = new Vector3(Scale, Scale, 1f);
    }

    internal override void KeepDockVisible(RectTransform dock, bool left)
    {
        if (Viewport is not { } viewport || dock.rect.width <= 0f) return;
        var extent = (TerminalWindowMetrics.DockGap + dock.rect.width) * Scale;
        if (viewport.rect.width < _window.widthPixels + extent) return;
        var origin = Rect.localPosition;
        var x = left ? Mathf.Max(origin.x, viewport.rect.xMin + extent)
            : Mathf.Min(origin.x, viewport.rect.xMax - _window.widthPixels - extent);
        if (!Mathf.Approximately(x, origin.x)) Rect.localPosition = new Vector3(x, origin.y, origin.z);
    }

    protected override void Focus()
    {
        if (_window.IsVisible()) _window.ToFront();
    }

    internal override void Shield(RectTransform area, string name, bool flyout = false)
    {
        var shield = NativeWindowLayer.AttachInputShield(area, name);
        shield.SetParent(_window.handler);
        shield.rectTransform.SetParent(area, false);
        shield.rectTransform.SetAsFirstSibling();
        shield.InitEventHandler().eventHandler.mouseDownFunc.Add(_ => { Focus(); return true; });
        if (flyout) area.gameObject.AddComponent<TerminalContentInputShield>();
    }
}
