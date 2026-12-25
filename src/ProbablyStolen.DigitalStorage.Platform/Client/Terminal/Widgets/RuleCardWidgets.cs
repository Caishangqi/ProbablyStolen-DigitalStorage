using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>
/// The rule card look shared by the partition and stacking pages: a lightly filled row per rule with fixed-size
/// controls, so long values never widen a card.
/// </summary>
internal static class RuleCardWidgets
{
    /// <summary>The height of one control in a card.</summary>
    internal const float ControlHeight = 28f;

    /// <summary>The inner padding of a card.</summary>
    internal const float CardPadding = 6f;

    // Room kept beside the cards when the scroll view's scrollbar width cannot be read.
    private const float ScrollGutter = 16f;

    /// <summary>The fill of a card.</summary>
    internal static readonly Color CardFill = new(1f, 1f, 1f, 0.06f);

    /// <summary>The fill of an alternate table row.</summary>
    internal static readonly Color StripeFill = new(1f, 1f, 1f, 0.04f);

    /// <summary>The inner padding of a rule list box: the native intake inset.</summary>
    internal const float ListPadding = MachineryBox.RecessInset;

    /// <summary>
    /// Opens the intake that holds a rule list, shown even when empty so players see where rules will appear; the
    /// caller closes it.
    /// </summary>
    internal static void BeginListBox(UiComposition builder, float gap, float width)
    {
        var box = MachinerySection.BeginIntake(builder, width, gap).gameObject;
        var layout = box.GetComponent<LayoutElement>()!;
        layout.minHeight = ControlHeight + 2 * CardPadding + 2 * ListPadding;
    }

    /// <summary>Opens a framed notice box for validation messages; the caller closes it.</summary>
    internal static void BeginNoticeBox(UiComposition builder)
    {
        builder.BeginColumn(2f);
        var box = builder.CurrentContainer;
        var image = UiComponentFactory.AttachImage(box);
        image.sprite = MachineryStyle.Intake;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 0.5f;
        image.raycastTarget = false;
        if (box.GetComponent<VerticalLayoutGroup>() is { } column) column.padding = new RectOffset(10, 10, 8, 8);
    }

    /// <summary>Opens a card row of a fixed width; the caller closes it.</summary>
    internal static void BeginCard(UiComposition builder, float gap, float width)
    {
        builder.BeginRow(gap, TextAnchor.MiddleLeft);
        Fill(builder.CurrentContainer.gameObject, CardFill);
        if (builder.CurrentContainer.GetComponent<HorizontalLayoutGroup>() is { } card)
            card.padding = new RectOffset((int)CardPadding, (int)CardPadding, (int)CardPadding, (int)CardPadding);
        FixWidth(builder.CurrentContainer.gameObject, width);
    }

    /// <summary>Cuts a label with an ellipsis instead of wrapping it.</summary>
    internal static void Ellipsis(UiText label) => Ellipsis(label.Text);

    internal static void Ellipsis(UiButton button) => Ellipsis(button.Text);

    private static void Ellipsis(TMP_Text? text)
    {
        if (text == null) return;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.enableWordWrapping = false;
    }

    /// <summary>
    /// Lets the list box provide the fill and, when <paramref name="overflows"/>, reserves a separate gutter for the native
    /// scroll bar. A list that fits uses the full width, so its rows line up with the controls above and below. A list
    /// that keeps its rows calls <see cref="SetListGutter"/> when the row count changes. Returns the row width.
    /// </summary>
    internal static float ConfigureListScroll(UiScrollView view, float width, float gap, bool overflows = true)
    {
        FixWidth(view.Root, width);
        var scroll = view.Scroll;
        if (view.Rect != view.Viewport && view.Root.GetComponent<Image>() is { } background)
        {
            var color = background.color;
            color.a = 0;
            background.color = color;
        }
        scroll.horizontal = false;
        if (scroll.verticalScrollbar != null)
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        view.Viewport.anchorMin = Vector2.zero;
        view.Viewport.anchorMax = Vector2.one;
        view.Viewport.offsetMin = Vector2.zero;
        var gutter = SetListGutter(scroll, view.Viewport, overflows);
        // The viewport Image still provides the mask geometry and the wheel hit area.
        if (view.Viewport.GetComponent<Mask>() is { } mask) mask.showMaskGraphic = false;
        view.Content.anchorMin = new Vector2(0, 1);
        view.Content.anchorMax = Vector2.one;
        view.Content.pivot = new Vector2(0, 1);
        view.Content.anchoredPosition = Vector2.zero;
        view.Content.sizeDelta = new Vector2(0, view.Content.sizeDelta.y);
        if (view.Content.GetComponent<VerticalLayoutGroup>() is { } column)
        {
            column.padding = new RectOffset();
            column.spacing = gap;
        }

        return width - gutter;
    }

    /// <summary>Reserves or frees the gutter beside the rows and returns its width.</summary>
    internal static float SetListGutter(ScrollRect scroll, RectTransform viewport, bool overflows)
    {
        var gutter = overflows ? ScrollbarSpace(scroll) + 8f : 0f;
        viewport.offsetMax = new Vector2(-gutter, 0f);
        return gutter;
    }

    /// <summary>Gets the width a scroll view's vertical scrollbar takes beside its content.</summary>
    private static float ScrollbarSpace(ScrollRect scroll)
    {
        var bar = scroll.verticalScrollbar;
        var width = bar == null ? 0f : ((RectTransform)bar.transform).rect.width;
        return width > 0f ? width + Math.Max(0f, scroll.verticalScrollbarSpacing) : ScrollGutter;
    }

    /// <summary>Fixes an object's layout width.</summary>
    internal static void FixWidth(GameObject target, float width)
    {
        var layout = target.GetComponent<LayoutElement>() ?? target.AddComponent<LayoutElement>();
        layout.layoutPriority = 2;
        layout.minWidth = layout.preferredWidth = width;
        layout.flexibleWidth = 0f;
    }

    /// <summary>Fills an object with a flat color that does not catch the pointer.</summary>
    internal static void Fill(GameObject target, Color color)
    {
        var image = UiComponentFactory.AttachImage((RectTransform)target.transform);
        image.sprite = MachineryStyle.White;
        image.type = Image.Type.Simple;
        image.color = color;
        image.raycastTarget = false;
    }

    // TMP_InputField reports its text size at priority 1; priority 2 keeps long values from widening the card.
    /// <summary>Fixes a control's size.</summary>
    internal static void SetSize(UiControl control, float width, float height)
    {
        var layout = control.Layout;
        layout.layoutPriority = 2;
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = height;
        layout.flexibleWidth = layout.flexibleHeight = 0f;
    }
}
