using System;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

internal abstract class UiSurface
{
    private readonly UiComponentFactory _factory;

    protected UiSurface(UiComponentFactory factory) => _factory = factory;

    internal abstract RectTransform Rect { get; }
    internal RectTransform? Viewport => Rect.parent as RectTransform;
    internal abstract float Scale { get; }
    internal abstract void AnchorDock(RectTransform dock, bool left);
    internal virtual void KeepDockVisible(RectTransform dock, bool left) { }
    internal abstract void Shield(RectTransform area, string name, bool flyout = false);
    protected virtual void Focus() { }

    internal UiPanel Panel(RectTransform parent, float width, float height, TextAnchor alignment, float padding, float spacing) =>
        UiComposition.ConfigurePanel(_factory.CreatePanel(parent).Require(), width, height, alignment, padding, spacing);

    internal UiText Header(RectTransform parent, string text) => _factory.CreateHeader(parent, text).Require();

    internal UiButton Button(RectTransform parent, Action onClick) => _factory.CreateButton(parent, string.Empty, () =>
    {
        Focus();
        onClick();
    }).Require();
}
