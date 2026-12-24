using TMPro;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>Layout helpers shared by the terminal window and its views.</summary>
internal static class TerminalControls
{
    /// <summary>Fixes a control to one size in its layout group.</summary>
    internal static void SetSize(UiControl control, float width, float height = 32f)
    {
        var layout = control.Layout;
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = height;
        layout.flexibleWidth = layout.flexibleHeight = 0f;
    }

    /// <summary>
    /// Fixes a button to the width its label needs, measured from the font so a page not shown yet measures too, and
    /// never wider than <paramref name="maxWidth"/>.
    /// </summary>
    internal static void FitWidth(UiButton button, float height, float maxWidth)
    {
        const float LabelPad = 12f;
        var label = button.Text;
        var needed = label == null ? maxWidth
            : Mathf.Ceil(label.GetPreferredValues(label.text).x + label.margin.x + label.margin.z) + 2 * LabelPad;
        SetSize(button, Mathf.Min(maxWidth, needed), height);
    }

    /// <summary>
    /// Wraps a line of text at <paramref name="width"/>. Text left at its own length widens the page it is on, which
    /// takes its width from its widest child.
    /// </summary>
    internal static void Wrap(UiText label, float width)
    {
        label.Text.enableWordWrapping = true;
        label.Text.overflowMode = TextOverflowModes.Overflow;
        Widgets.RuleCardWidgets.FixWidth(label.Root, width);
    }

    /// <summary>
    /// Enlarges a label's or an input's text, placeholder included, by <paramref name="step"/> units over the size its
    /// native prefab gave it. Call once, right after the control is created.
    /// </summary>
    internal static void GrowText(UiControl control, int step)
    {
        if (step == 0) return;
        if (control.TooltipText != null) control.TooltipText.fontSize += step;
        if (control is not UiInput input) return;
        input.Text.fontSize += step;
        input.Placeholder.fontSize += step;
    }
}
