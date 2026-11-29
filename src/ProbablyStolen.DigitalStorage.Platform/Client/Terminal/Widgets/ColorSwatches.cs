using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>
/// Preset color swatches shared by the color pickers. Each swatch is a native button with a color chip inside, so it
/// keeps the native normal, hover and pressed look; the swatch of the current color stays pressed and its chip is
/// framed, so players can see which color is chosen without reading the hex value.
/// </summary>
internal static class ColorSwatches
{
    // Leaves the native button bevel visible around the chip.
    private const float ChipInset = 6f;

    // The native tooltip white; it sits on the dark pressed button, so it stays visible around light chips too.
    private static readonly Color FrameLight = new Color32(0xC4, 0xC4, 0xB0, 255);

    /// <summary>Adds one button per preset color; the preset equal to <paramref name="currentRgb"/> is shown chosen.</summary>
    internal static void AddPresets(CustomUIBuilder builder, int currentRgb, float size, Func<StackingMarker, Color> tint,
        Action<StackingMarker> choose)
    {
        if (builder == null) throw new ArgumentNullException(nameof(builder));
        if (tint == null) throw new ArgumentNullException(nameof(tint));
        if (choose == null) throw new ArgumentNullException(nameof(choose));
        foreach (var preset in StackingMarker.Presets)
        {
            var color = preset;
            builder.AddPointerButton(string.Empty, () => choose(color));
            RuleCardWidgets.SetSize(builder.Last, size, size);
            var chosen = color.Rgb == currentRgb;
            if (chosen) HoldPressed(builder.Last.root.GetComponent<Button>(), builder.Last.image);
            AddChip(builder.Last.root.transform, tint(color), chosen);
            TerminalTooltipPresenter.SetButtonText(builder.Last, color.Format());
        }
    }

    /// <summary>
    /// Adds a pressed, inert button showing the current color, which may be a custom value no preset matches.
    /// </summary>
    internal static void AddPreview(CustomUIBuilder builder, Color color, float size)
    {
        if (builder == null) throw new ArgumentNullException(nameof(builder));
        builder.AddPointerButton(string.Empty, () => { });
        RuleCardWidgets.SetSize(builder.Last, size, size);
        var button = builder.Last.root.GetComponent<Button>();
        HoldPressed(button, builder.Last.image);
        if (button != null)
        {
            button.transition = Selectable.Transition.None;
            button.interactable = false;
        }
        if (builder.Last.image != null) builder.Last.image.raycastTarget = false;
        AddChip(builder.Last.root.transform, color, framed: true);
    }

    /// <summary>Shows the button's own pressed sprite at rest and on hover, as a chosen option stays pressed.</summary>
    private static void HoldPressed(Button? button, Image? image)
    {
        if (button == null || image == null || button.spriteState.pressedSprite is not { } pressed) return;
        image.sprite = pressed;
        var state = button.spriteState;
        state.highlightedSprite = pressed;
        button.spriteState = state;
    }

    private static void AddChip(Transform button, Color color, bool framed)
    {
        var chip = new GameObject("color_chip", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        chip.transform.SetParent(button, false);
        // The button lays out its label; the chip is placed by its anchors instead.
        chip.GetComponent<LayoutElement>().ignoreLayout = true;
        var rect = (RectTransform)chip.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(ChipInset, ChipInset);
        rect.offsetMax = new Vector2(-ChipInset, -ChipInset);
        var image = chip.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        if (!framed) return;
        var frame = chip.AddComponent<Outline>();
        frame.effectColor = FrameLight;
        frame.effectDistance = new Vector2(1f, -1f);
    }
}
