using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using TMPro;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.DisplaySettings;

/// <summary>
/// The slot size, icon margin and dock button size page. A choice is saved at once; the window then rebuilds at the new
/// size and shows this page again, so the player sees the result without leaving it.
/// </summary>
internal sealed class DisplaySettingsScreen : SubScreen
{
    private const float Gap = 6f;
    private const float ButtonHeight = 32f;

    internal DisplaySettingsScreen(TerminalWindowHost window) : base(window)
    {
    }

    /// <inheritdoc />
    public override string ScreenId => DisplaySettingsFeature.ScreenId;

    internal override bool FitsContent => true;

    internal override SubScreen Reopen() => new DisplaySettingsScreen(Window);

    protected override bool BuildContent(CustomUIBuilder builder)
    {
        var text = Window.Text;
        var slots = Window.SlotMetrics;
        var width = TerminalWindowMetrics.GetGridWidth(slots);
        var service = Window.SlotMetricsService;
        MachinerySection.BeginPanel(builder, text.Get("display_settings_slot_size"), width);
        AddChoices(builder, DisplaySettingsFeature.Sizes, slots.RequestedTier, width,
            tier => text.Get(DisplaySettingsFeature.SizeLabelKey(tier)), service.SetSlotSize);
        if (slots.IsReduced)
        {
            builder.AddLabel(text.Get("display_settings_reduced",
                text.Get(DisplaySettingsFeature.SizeLabelKey(slots.EffectiveTier))));
            Wrap(builder.Last, width);
        }

        builder.End();
        MachinerySection.BeginPanel(builder, text.Get("display_settings_icon_margin"), width);
        AddChoices(builder, DisplaySettingsFeature.IconMargins, slots.MarginTier, width,
            margin => text.Get(DisplaySettingsFeature.IconMarginLabelKey(margin)), service.SetIconMargin);
        builder.End();
        MachinerySection.BeginPanel(builder, text.Get("display_settings_dock_button_size"), width);
        AddChoices(builder, DisplaySettingsFeature.Sizes, slots.DockTier, width,
            tier => text.Get(DisplaySettingsFeature.SizeLabelKey(tier)), service.SetDockButtonSize);
        builder.End();
        builder.AddLabel(text.Get("display_settings_note"));
        Wrap(builder.Last, width);
        return true;
    }

    private static void AddChoices<T>(CustomUIBuilder builder, IReadOnlyList<T> choices, T selected, float width,
        Func<T, string> label, Action<T> choose) where T : struct, Enum
    {
        var buttonWidth = (width - Gap * (choices.Count - 1)) / choices.Count;
        builder.BeginRow(Gap);
        foreach (var choice in choices)
        {
            var value = choice;
            builder.AddPointerButton(label(value), () => choose(value));
            TerminalControls.SetSize(builder.Last, buttonWidth, ButtonHeight);
            TabChoice.Style(builder.Last, EqualityComparer<T>.Default.Equals(value, selected));
        }

        builder.End();
    }

    private static void Wrap(CustomUIElement label, float width)
    {
        if (label.text != null)
        {
            label.text.fontSize = 14f;
            label.text.enableWordWrapping = true;
            label.text.overflowMode = TextOverflowModes.Overflow;
        }

        TerminalControls.SetSize(label, width, -1f);
    }
}
