using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>A flat bar that fills from the left, as the IO Port progress and the controller's stored energy show.</summary>
internal static class ProgressBar
{
    private const float Height = 8f;
    private static readonly Color Track = new(41f / 255f, 34f / 255f, 52f / 255f, 1f);
    private static readonly Color Fill = new(125f / 255f, 169f / 255f, 210f / 255f, 1f);

    /// <summary>Adds a bar as wide as its parent allows and returns its fill, sized by <see cref="Set"/>.</summary>
    internal static RectTransform Add(RectTransform parent, string name)
    {
        var track = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        track.transform.SetParent(parent, false);
        track.color = Track;
        track.raycastTarget = false;
        var layout = track.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = layout.preferredHeight = Height;
        layout.flexibleWidth = 1f;
        var fill = new GameObject("fill", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        fill.transform.SetParent(track.transform, false);
        fill.color = Fill;
        fill.raycastTarget = false;
        fill.rectTransform.anchorMin = Vector2.zero;
        fill.rectTransform.anchorMax = new Vector2(0f, 1f);
        fill.rectTransform.offsetMin = fill.rectTransform.offsetMax = Vector2.zero;
        return fill.rectTransform;
    }

    /// <summary>Fills <paramref name="ratio"/> of the bar, clamped to 0 through 1.</summary>
    internal static void Set(RectTransform? fill, float ratio)
    {
        if (fill != null) fill.anchorMax = new Vector2(Mathf.Clamp01(ratio), 1f);
    }
}
