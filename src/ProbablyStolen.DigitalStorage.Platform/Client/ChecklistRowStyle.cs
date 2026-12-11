using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>The look of a selectable list row: a hover tint, a lit background and accent bar when selected.</summary>
internal static class ChecklistRowStyle
{
    private const string BarName = "digital_storage_dropdown_selected";
    private static readonly Color RowHover = new(1f, 1f, 1f, 0.12f);
    private static readonly Color Accent = MachineryStyle.TAB_TEXT_HOVER;

    /// <summary>Styles a newly built row.</summary>
    internal static void Apply(UiButton row, bool selected, float height, bool preserveFontSize = false)
    {
        if (row.Image != null)
        {
            row.Image.sprite = MachineryStyle.White;
            row.Image.type = Image.Type.Simple;
            row.Image.color = RowHover;
        }

        if (row.Button != null)
        {
            row.Button.transition = Selectable.Transition.ColorTint;
            var colors = row.Button.colors;
            colors.normalColor = colors.selectedColor = Background(selected);
            colors.highlightedColor = colors.pressedColor = Color.white;
            row.Button.colors = colors;
            // Changing Selectable.transition starts a fade from the image color, making new rows flash.
            row.Button.targetGraphic?.CrossFadeColor(colors.normalColor, 0f, true, true);
        }

        if (row.Root.GetComponent<HorizontalLayoutGroup>() is { } layout)
        {
            layout.padding = new RectOffset(10, 6, 0, 0);
            layout.childAlignment = TextAnchor.MiddleLeft;
        }

        if (row.Text != null)
        {
            if (preserveFontSize && row.Text.enableAutoSizing)
            {
                row.Text.fontSize = row.Text.fontSizeMax;
                row.Text.enableAutoSizing = false;
            }
            row.Text.alignment = TextAlignmentOptions.MidlineLeft;
            row.Text.overflowMode = TextOverflowModes.Ellipsis;
            row.Text.enableWordWrapping = false;
            var label = row.Text.GetComponent<LayoutElement>() ?? row.Text.gameObject.AddComponent<LayoutElement>();
            label.layoutPriority = 2;
            label.preferredWidth = 0f;
            label.flexibleWidth = 1f;
        }

        var size = row.Root.GetComponent<LayoutElement>() ?? row.Root.AddComponent<LayoutElement>();
        // Outranks the control's own layout values (TMP text reports priority 1).
        size.layoutPriority = 2;
        size.minHeight = size.preferredHeight = height;
        size.flexibleHeight = 0f;
        AddBar(row.Root.transform);
        SetSelected(row, selected);
    }

    /// <summary>
    /// Shows a kept row as selected or not. The button keeps its state, so a row under the pointer stays lit instead of
    /// fading in again as a rebuilt row would.
    /// </summary>
    internal static void SetSelected(UiButton row, bool selected)
    {
        if (row.Button != null)
        {
            var colors = row.Button.colors;
            colors.normalColor = colors.selectedColor = Background(selected);
            row.Button.colors = colors;
        }

        if (row.Text != null) row.Text.color = selected ? MachineryStyle.VALUE_TEXT : MachineryStyle.BODY_TEXT;
        row.Root.transform.Find(BarName)?.gameObject.SetActive(selected);
    }

    private static Color Background(bool selected) => new(1f, 1f, 1f, selected ? 0.5f : 0f);

    private static void AddBar(Transform row)
    {
        var bar = UiComponentFactory.CreateImage(BarName).Image;
        bar.transform.SetParent(row, false);
        bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        bar.sprite = MachineryStyle.White;
        bar.color = Accent;
        bar.raycastTarget = false;
        var rect = bar.rectTransform;
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(3f, 0f);
        rect.anchoredPosition = Vector2.zero;
    }
}
