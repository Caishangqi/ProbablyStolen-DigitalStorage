using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>The colored bar at the left edge of a category row: the native type color or the player's color.</summary>
internal static class CategoryStripe
{
    internal const float Width = 4f;

    /// <summary>Gets the bar color of a category, or null when it has none.</summary>
    internal static Color? ColorOf(TerminalCategory category) =>
        category.Type is { } type ? GameItemTypes.Color(type) : category.Color is { } rgb ? FromRgb(rgb) : null;

    internal static Color FromRgb(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

    /// <summary>Adds the bar to <paramref name="row"/>, <paramref name="offset"/> from its left edge and inset vertically.</summary>
    internal static Image Add(GameObject row, Color color, float offset, float inset)
    {
        var strip = new GameObject("digital_storage_category_color", typeof(RectTransform)).AddComponent<Image>();
        strip.transform.SetParent(row.transform, false);
        strip.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        strip.sprite = MachineryStyle.White;
        strip.color = color;
        strip.raycastTarget = false;
        var rect = strip.rectTransform;
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(Width, -2f * inset);
        rect.anchoredPosition = new Vector2(offset, 0f);
        return strip;
    }
}
