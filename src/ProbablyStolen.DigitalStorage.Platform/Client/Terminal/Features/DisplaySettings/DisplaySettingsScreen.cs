using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using TMPro;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.DisplaySettings;

/// <summary>
/// The slot size, icon margin and dock button size page. A choice is saved after the new layout is published.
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

    internal override float MinimumContentWidth => 384f;
    internal override bool FitsContentHeight => true;

    internal override SubScreen CreateLayoutPage() => new DisplaySettingsScreen(Window);

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        var slots = Window.Metrics;
        var width = MinimumContentWidth;
        var service = Window.UiMetricsService;
        MachinerySection.BeginPanel(builder, text.Get("display_settings_slot_size"), width);
        AddChoices(builder, DisplaySettingsFeature.Sizes, slots.RequestedTier, width,
            tier => text.Get(DisplaySettingsFeature.SizeLabelKey(tier)), tier => service.SetSlotSize(Window, tier));
        if (slots.IsReduced)
        {
            var notice = builder.AddLabel(text.Get("display_settings_reduced",
                text.Get(DisplaySettingsFeature.SizeLabelKey(slots.EffectiveTier))));
            Wrap(notice, width);
        }

        builder.End();
        MachinerySection.BeginPanel(builder, text.Get("display_settings_icon_margin"), width);
        AddChoices(builder, DisplaySettingsFeature.IconMargins, slots.MarginTier, width,
            margin => text.Get(DisplaySettingsFeature.IconMarginLabelKey(margin)), margin => service.SetIconMargin(Window, margin));
        builder.End();
        MachinerySection.BeginPanel(builder, text.Get("display_settings_dock_button_size"), width);
        AddChoices(builder, DisplaySettingsFeature.Sizes, slots.DockTier, width,
            tier => text.Get(DisplaySettingsFeature.SizeLabelKey(tier)), tier => service.SetDockButtonSize(Window, tier));
        builder.End();
        var note = builder.AddLabel(text.Get("display_settings_note"));
        Wrap(note, width);
        return true;
    }

    private static void AddChoices<T>(UiComposition builder, IReadOnlyList<T> choices, T selected, float width,
        Func<T, string> label, Action<T> choose) where T : struct, Enum
    {
        var buttonWidth = (width - Gap * (choices.Count - 1)) / choices.Count;
        builder.BeginRow(Gap);
        foreach (var choice in choices)
        {
            var value = choice;
            var button = builder.AddPointerButton(label(value), () => choose(value));
            TerminalControls.SetSize(button, buttonWidth, ButtonHeight);
            TabChoice.Style(button, EqualityComparer<T>.Default.Equals(value, selected));
        }

        builder.End();
    }

    private static void Wrap(UiText label, float width)
    {
        if (label.Text != null)
        {
            label.Text.fontSize = 14f;
            label.Text.enableWordWrapping = true;
            label.Text.overflowMode = TextOverflowModes.Overflow;
        }

        TerminalControls.SetSize(label, width, -1f);
    }
}
