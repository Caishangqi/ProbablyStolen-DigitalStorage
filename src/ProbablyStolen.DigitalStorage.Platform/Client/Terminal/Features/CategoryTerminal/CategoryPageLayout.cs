using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>The layout the category settings pages share: a fixed body width and fixed-height card lists.</summary>
internal static class CategoryPageLayout
{
    internal const float Gap = 4f;
    // Lists keep this height whatever they hold, so the page does not resize as categories come and go.
    private const int VisibleRows = 6;
    private const float RowHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;

    // The pages keep the default width; only the slot grids follow the slot size setting.
    internal static float BodyWidth => TerminalWindowMetrics.GetGridWidth(ProbablyStolen.DigitalStorage.Api.Client.SlotMetrics.Default) + 36f;

    /// <summary>Opens a panel of the page's body width; the caller closes it with <c>End</c>.</summary>
    internal static RectTransform BeginBox(CustomUIBuilder builder, string title, string? note = null) =>
        MachinerySection.BeginPanel(builder, title, BodyWidth, note);

    /// <summary>Opens a fixed-height list box with its scroll view; the caller closes both. Returns the card width.</summary>
    internal static float BeginList(CustomUIBuilder builder, int count, out ScrollRect? scroll)
    {
        RuleCardWidgets.BeginListBox(builder, Gap, BodyWidth);
        var inner = BodyWidth - 2 * RuleCardWidgets.ListPadding;
        var parent = builder.CurrentContainer;
        builder.BeginScroll(VisibleRows * (RowHeight + Gap) - Gap);
        var view = parent.GetChild(parent.childCount - 1).gameObject;
        var width = RuleCardWidgets.ConfigureListScroll(view, inner, Gap, count > VisibleRows);
        scroll = view.GetComponentInChildren<ScrollRect>(true);
        return width;
    }

    /// <summary>A muted line under the list naming the outcome of the last edit.</summary>
    internal static void Status(CustomUIBuilder builder, ModText text, string? messageKey, string idleKey)
    {
        builder.AddLabel(text.Get(messageKey ?? idleKey));
        RuleCardWidgets.FixWidth(builder.Last.root, BodyWidth);
        Muted(builder.Last);
    }

    internal static void Muted(CustomUIElement label)
    {
        if (label.text != null) label.text.color = MachineryStyle.BUTTON_TEXT_DISABLED;
    }

    internal static void Enable(CustomUIElement control, bool enabled)
    {
        if (control.button != null) control.button.interactable = enabled;
        if (control.input != null) control.input.interactable = enabled;
    }

    internal static float Offset(ScrollRect? scroll) => scroll?.content?.anchoredPosition.y ?? 0f;

    internal static void RestoreScroll(ScrollRect? scroll, float offset)
    {
        if (scroll == null || scroll.content == null || scroll.viewport == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)scroll.transform);
        scroll.StopMovement();
        var maxOffset = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
        scroll.verticalNormalizedPosition = maxOffset <= 0f ? 1f : 1f - Mathf.Clamp(offset, 0f, maxOffset) / maxOffset;
    }
}
