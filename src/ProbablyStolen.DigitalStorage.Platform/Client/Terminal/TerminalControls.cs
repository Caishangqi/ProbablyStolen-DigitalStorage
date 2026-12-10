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
