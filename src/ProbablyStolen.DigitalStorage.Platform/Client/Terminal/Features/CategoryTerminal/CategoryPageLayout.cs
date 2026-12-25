using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>The layout the category settings pages share: a fixed body width, boxes and the status line.</summary>
internal static class CategoryPageLayout
{
    internal const float Gap = 4f;

    // The pages keep the default width; only the slot grids follow the slot size setting.
    internal static float BodyWidth => TerminalWindowMetrics.GetGridWidth(ProbablyStolen.DigitalStorage.Api.Client.UiMetricsSnapshot.Default) + 36f;

    /// <summary>Opens a panel of the page's body width; the caller closes it with <c>End</c>.</summary>
    internal static RectTransform BeginBox(UiComposition builder, string title, string? note = null) =>
        MachinerySection.BeginPanel(builder, title, BodyWidth, note);

    /// <summary>A muted line under the list naming the outcome of the last edit.</summary>
    internal static void Status(UiComposition builder, ModText text, string? messageKey, string idleKey)
    {
        var label = builder.AddLabel(text.Get(messageKey ?? idleKey));
        RuleCardWidgets.FixWidth(label.Root, BodyWidth);
        Muted(label);
    }

    internal static void Muted(UiText label)
    {
        label.Text.color = MachineryStyle.BUTTON_TEXT_DISABLED;
    }

    internal static void Enable(UiInput control, bool enabled) => control.Input.interactable = enabled;

    internal static void Enable(UiButton control, bool enabled) => control.Button.interactable = enabled;
}
