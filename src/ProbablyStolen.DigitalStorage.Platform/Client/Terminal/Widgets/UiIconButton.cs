using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

internal static class UiIconButton
{
    // The same step as an indented panel line.
    private const int DetailIndent = 4;

    internal static UiButton Add(UiSurface surface, RectTransform parent, ModText text, ButtonIcons icons,
        UiMetricsSnapshot slots, UiDockEntry state, Action onClick)
    {
        var side = TerminalWindowMetrics.GetDockButton(slots);
        var button = AddIcon(surface.Button(parent, onClick), icons, state.Appearance.IconKey, state.Selected, side, side,
            TerminalWindowMetrics.GetDockIcon(slots));
        button.SetInteractable(state.Enabled);
        SetTooltip(button, text, state);
        return button;
    }

    private static void SetTooltip(UiButton button, ModText text, UiDockEntry state)
    {
        var appearance = state.Appearance;
        var tooltip = appearance.LiteralTooltip ? appearance.TooltipKey
            : appearance.TooltipArgKey == null ? text.Get(appearance.TooltipKey)
            : text.Get(appearance.TooltipKey, text.Get(appearance.TooltipArgKey));
        for (var depth = 0; depth < appearance.DetailKeys.Count; depth++)
            tooltip += "\n" + new string(' ', DetailIndent * (depth + 1)) + text.Get(appearance.DetailKeys[depth]);
        TerminalTooltipPresenter.SetButtonText(button, tooltip);
    }

    internal static UiButton AddIcon(UiComposition builder, ButtonIcons icons, string key, bool selected,
        Action onClick, float size) => AddIcon(builder, icons, key, selected, onClick, size, size);

    internal static UiButton AddIcon(UiComposition builder, ButtonIcons icons, string key, bool selected,
        Action onClick, float width, float height) => AddIcon(builder, icons, key, selected, onClick, width, height, 32f);

    /// <summary>Adds an icon button; the icon is <paramref name="iconSide"/> wide unless the button is too small for it.</summary>
    internal static UiButton AddIcon(UiComposition builder, ButtonIcons icons, string key, bool selected,
        Action onClick, float width, float height, float iconSide)
    {
        var button = builder.AddPointerButton(string.Empty, onClick);
        return AddIcon(button, icons, key, selected, width, height, iconSide);
    }

    internal static UiButton AddIcon(UiButton element, ButtonIcons icons, string key, bool selected,
        float width, float height, float iconSide)
    {
        TerminalControls.SetSize(element, width, height);
        if (element.Text != null) element.Text.gameObject.SetActive(false);
        var sprite = icons.Get(key);
        if (sprite != null) AddArtwork(element.Rect, sprite, width, height, iconSide);
        if (selected) AddSelectionFrame(element.Rect);
        return element;
    }

    private static void AddArtwork(RectTransform parent, Sprite sprite, float width, float height, float iconSide)
    {
        var image = UiComponentFactory.CreateImage("button_icon", parent).Image;
        image.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        image.rectTransform.anchorMin = image.rectTransform.anchorMax = image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        image.rectTransform.anchoredPosition = Vector2.zero;
        var iconSize = Mathf.Min(iconSide, Mathf.Min(width, height) - 4f);
        image.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);
        image.raycastTarget = false;
        image.sprite = sprite;
    }

    /// <summary>Adds the one-pixel frame that marks a selected button; toggle the returned object to show or hide it.</summary>
    internal static GameObject AddSelectionFrame(Transform parent)
    {
        var frame = UiComponentFactory.CreateRect("selection_frame");
        frame.SetParent(parent, false);
        frame.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        frame.anchorMin = Vector2.zero;
        frame.anchorMax = Vector2.one;
        frame.offsetMin = frame.offsetMax = Vector2.zero;
        AddBorder(frame, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -1f), Vector2.zero);
        AddBorder(frame, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 1f));
        AddBorder(frame, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(1f, 0f));
        AddBorder(frame, new Vector2(1f, 0f), Vector2.one, new Vector2(-1f, 0f), Vector2.zero);
        return frame.gameObject;
    }

    private static void AddBorder(Transform parent, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        var line = UiComponentFactory.CreateImage("selection_border").Image;
        line.transform.SetParent(parent, false);
        line.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        line.raycastTarget = false;
        line.color = MachineryStyle.VALUE_TEXT;
        line.rectTransform.anchorMin = min;
        line.rectTransform.anchorMax = max;
        line.rectTransform.offsetMin = offsetMin;
        line.rectTransform.offsetMax = offsetMax;
    }
}
