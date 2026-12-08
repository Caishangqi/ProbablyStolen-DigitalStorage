using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The labelled box of native machine windows (<c>MachineryPanel</c> with a <c>MachineryLabel</c>) for layout-driven
/// pages: a bevel frame, a notched label plate centred at the top and a recessed plate for the content. One sprite pixel
/// is two layout units, as the machinery sprites are drawn, so every size here is the native pixel size doubled.
/// </summary>
internal static class MachineryBox
{
    /// <summary>The inner margin of the frame.</summary>
    internal const int Padding = 2 * MachineryStyle.PANEL_PAD;

    /// <summary>The distance from the frame's top to its label plate.</summary>
    internal const int LabelTop = 2 * MachineryStyle.LABEL_Y;

    /// <summary>The label plate height.</summary>
    internal const int LabelHeight = 2 * MachineryStyle.LABEL_H;

    /// <summary>The gap between the label plate and the content.</summary>
    internal const int LabelGap = 2 * MachineryStyle.CONTENT_Y - LabelTop - LabelHeight;

    /// <summary>The inset of content on a recessed plate.</summary>
    internal const int RecessInset = 2 * MachineryStyle.INTAKE_PAD;

    private const int LabelTextSize = 2 * MachineryStyle.LABEL_TEXT_SIZE;
    private const int LabelTextPad = 2 * MachineryStyle.LABEL_TEXT_PAD;
    private const int LabelMinWidth = 2 * MachineryStyle.LABEL_MIN_W;

    /// <summary>
    /// Draws the frame behind <paramref name="box"/>, a vertical layout, and sets its padding so the first child, the
    /// label row, starts <paramref name="labelTop"/> below the top. The frame takes the pointer, so nothing beneath the
    /// box answers through its gaps.
    /// </summary>
    internal static void Frame(GameObject box, int labelTop = LabelTop)
    {
        var frame = box.GetComponent<Image>() ?? box.AddComponent<Image>();
        Sliced(frame, MachineryStyle.BevelFrame, Color.white);
        frame.raycastTarget = true;
        if (box.GetComponent<VerticalLayoutGroup>() is { } layout)
            layout.padding = new RectOffset(Padding, Padding, labelTop, Padding);
    }

    /// <summary>
    /// Adds the label row to a framed box: the notched plate centred at its top, as wide as its text needs. The row is
    /// <paramref name="rowHeight"/> tall, at least the plate's height, so content below can start at a chosen line.
    /// </summary>
    internal static void AddLabel(RectTransform box, string text, float maxWidth, float rowHeight = LabelHeight)
    {
        var holder = new GameObject("machinery_label", typeof(RectTransform)).GetComponent<RectTransform>();
        holder.SetParent(box, false);
        var size = holder.gameObject.AddComponent<LayoutElement>();
        size.minHeight = size.preferredHeight = Mathf.Max(LabelHeight, rowHeight);
        size.flexibleWidth = 1f;

        var plate = AddPlate(holder, text, maxWidth);
        plate.anchorMin = plate.anchorMax = plate.pivot = new Vector2(0.5f, 1f);
    }

    /// <summary>
    /// Adds the notched label plate with its text to <paramref name="parent"/>, as wide as the text needs plus the native
    /// margin and never narrower than the native minimum or wider than <paramref name="maxWidth"/>. The caller places it.
    /// </summary>
    internal static RectTransform AddPlate(Transform parent, string text, float maxWidth)
    {
        var plate = NewPlate(parent);
        var label = NewPlateText(plate.transform, text);
        // Measured from the font, not the drawn mesh: the plate is often built under a page that is not shown yet, and
        // an inactive text reports no preferred width.
        var measured = Mathf.Ceil(label.GetPreferredValues(text).x);
        var width = Mathf.Min(maxWidth, Mathf.Max(LabelMinWidth, measured + 2 * LabelTextPad));
        var plateRect = plate.rectTransform;
        // Native plates have an even width; rounding up keeps the text from being cut by the rounding.
        plateRect.sizeDelta = new Vector2(2 * Mathf.Ceil(width / 2), LabelHeight);
        return plateRect;
    }

    /// <summary>
    /// Adds the notched label plate as a layout element of <paramref name="parent"/>: its width follows its text at
    /// every layout pass, never below the native minimum. When the row has too little room it gives way down to that
    /// minimum and the text ends in an ellipsis. Returns the plate with its image and text.
    /// </summary>
    internal static CustomUIElement AddLayoutPlate(Transform parent, string text)
    {
        var plate = NewPlate(parent);
        var row = plate.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(LabelTextPad, LabelTextPad, 0, 0);
        row.childAlignment = TextAnchor.MiddleCenter;
        row.childControlWidth = row.childControlHeight = true;
        row.childForceExpandWidth = row.childForceExpandHeight = true;
        var size = plate.gameObject.AddComponent<LayoutElement>();
        size.minWidth = LabelMinWidth;
        size.minHeight = size.preferredHeight = LabelHeight;
        size.flexibleWidth = size.flexibleHeight = 0f;

        var label = NewPlateText(plate.transform, text);
        var textSize = label.gameObject.AddComponent<LayoutElement>();
        // Lets the text give up width before the row overflows; its preferred width still comes from the text.
        textSize.minWidth = 0f;
        return new CustomUIElement { root = plate.gameObject, image = plate, text = label };
    }

    private static Image NewPlate(Transform parent)
    {
        var plate = new GameObject("plate", typeof(RectTransform)).AddComponent<Image>();
        plate.transform.SetParent(parent, false);
        Sliced(plate, MachineryStyle.PlateNotched, MachineryStyle.LABEL_PLATE);
        plate.raycastTarget = false;
        return plate;
    }

    private static TextMeshProUGUI NewPlateText(Transform plate, string text)
    {
        var label = new GameObject("text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        label.transform.SetParent(plate, false);
        if (CustomUIMachineryStyle.Font() is { } font) label.font = font;
        label.fontSize = LabelTextSize;
        label.color = MachineryStyle.LABEL_TEXT;
        label.fontStyle = FontStyles.UpperCase;
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;
        label.text = text;
        var textRect = label.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(LabelTextPad, 0f);
        textRect.offsetMax = new Vector2(-LabelTextPad, 0f);
        return label;
    }

    /// <summary>Lays the recessed plate of native machine info boxes behind <paramref name="target"/>.</summary>
    internal static void Recess(GameObject target)
    {
        var plate = target.GetComponent<Image>() ?? target.AddComponent<Image>();
        Sliced(plate, MachineryStyle.Intake, Color.white);
    }

    private static void Sliced(Image image, Sprite sprite, Color color)
    {
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 0.5f;
        image.color = color;
    }
}
