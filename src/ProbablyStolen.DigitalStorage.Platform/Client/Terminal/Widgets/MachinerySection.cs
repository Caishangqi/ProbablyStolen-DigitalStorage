using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>
/// The two native machine containers for layout-driven pages. A panel (<c>MachineryPanel</c>, the raised
/// <c>bevel_frame</c>) groups one section of a page under its label plate (<c>MachineryLabel</c>); an intake
/// (<c>MachineryIntake</c>, the sunken <c>intake</c> plate) holds what the section shows or collects: slot grids, lists
/// and readouts. Controls the player sets, such as inputs, buttons and tabs, sit on the panel itself.
/// </summary>
internal static class MachinerySection
{
    /// <summary>The gap between the rows of a panel.</summary>
    internal const float Gap = 4f;

    /// <summary>Gets the outer width of a panel whose controls are <paramref name="bodyWidth"/> wide.</summary>
    internal static float PanelWidth(float bodyWidth) => bodyWidth + 2 * MachineryBox.Padding;

    /// <summary>Gets the room inside an intake <paramref name="width"/> wide.</summary>
    internal static float IntakeInner(float width) => width - 2 * MachineryBox.RecessInset;

    /// <summary>
    /// Opens a panel titled by a plate at its top left, with an optional muted note on the right such as a count. The
    /// frame lies outside <paramref name="bodyWidth"/>, so the controls inside keep their sizes. Close it with
    /// <c>End</c>.
    /// </summary>
    internal static RectTransform BeginPanel(UiComposition builder, string title, float bodyWidth, string? note = null) =>
        BeginPanel(builder, title, bodyWidth, note, out _);

    internal static RectTransform BeginPanel(UiComposition builder, string title, float bodyWidth, string? note, out UiText? noteLabel)
    {
        var panel = builder.BeginColumn(Gap);
        MachineryBox.Frame(panel.gameObject, MachineryBox.Padding);
        RuleCardWidgets.FixWidth(panel.gameObject, PanelWidth(bodyWidth));
        noteLabel = PageTitle.Add(builder, title, bodyWidth, note);
        return panel;
    }

    /// <summary>
    /// Opens an intake <paramref name="width"/> wide whose content starts the native inset from its edges. Close it
    /// with <c>End</c>.
    /// </summary>
    internal static RectTransform BeginIntake(UiComposition builder, float width, float gap = Gap)
    {
        builder.BeginColumn(gap);
        var intake = builder.CurrentContainer;
        MachineryBox.Recess(intake.gameObject);
        if (intake.GetComponent<Image>() is { } plate) plate.raycastTarget = false;
        const int inset = MachineryBox.RecessInset;
        if (intake.GetComponent<VerticalLayoutGroup>() is { } column) column.padding = new RectOffset(inset, inset, inset, inset);
        RuleCardWidgets.FixWidth(intake.gameObject, width);
        return intake;
    }
}
