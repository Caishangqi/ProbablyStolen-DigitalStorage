using TMPro;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>
/// The title line of a terminal page or section, as native machine windows title their areas: the light label plate
/// on the left, as wide as its text, and an optional muted note on the right, such as a count. Only a title longer
/// than the line ends in an ellipsis, and then its hint shows it whole.
/// </summary>
internal static class PageTitle
{
    private const float Gap = 4f;
    private const float NoteWidth = 110f;

    /// <summary>Adds a title line <paramref name="width"/> wide.</summary>
    internal static void Add(CustomUIBuilder builder, string title, float width, string? note = null)
    {
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, width);
        var plate = MachineryBox.AddLayoutPlate(builder.CurrentContainer, title);
        builder.AddFlexibleSpace();
        if (note != null)
        {
            builder.AddLabel(note);
            RuleCardWidgets.FixWidth(builder.Last.root, NoteWidth);
            RuleCardWidgets.Ellipsis(builder.Last);
            if (builder.Last.text != null)
            {
                builder.Last.text.alignment = TextAlignmentOptions.MidlineRight;
                builder.Last.text.color = MachineryStyle.BUTTON_TEXT_DISABLED;
            }
        }

        builder.End();
        EllipsisHint.Attach(plate, title);
    }
}
