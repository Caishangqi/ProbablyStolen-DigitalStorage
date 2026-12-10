using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

internal sealed class CustomWindowSurface : UiSurface
{
    private readonly CustomUIWindow _window;

    internal CustomWindowSurface(CustomUIWindow window) : base(new UiComponentFactory(window)) => _window = window;

    internal override RectTransform Rect => _window.Rect;
    internal override float Scale => 1f;

    internal override void AnchorDock(RectTransform dock, bool left)
    {
        var side = left ? -1 : 1;
        dock.pivot = new Vector2(left ? 1f : 0f, 1f);
        dock.anchorMin = dock.anchorMax = new Vector2(left ? 0f : 1f, 1f);
        dock.anchoredPosition = new Vector2(side * TerminalWindowMetrics.DockGap, 0f);
    }

    internal override void Shield(RectTransform area, string name, bool flyout = false)
    {
        NativeWindowLayer.AttachInputShield(area, name);
        if (!flyout) return;
        area.gameObject.AddComponent<TerminalContentInputShield>();
        NativeWindowLayer.BlockWindowDrag(area.gameObject);
    }
}
