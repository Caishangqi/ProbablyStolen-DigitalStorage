using ProbablyStolen.DigitalStorage.Client.Workbench;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>Carries the scroll position of a list over to the list that replaces it in a redraw.</summary>
internal static class ListScroll
{
    /// <summary>Gets how far a list is scrolled from its top.</summary>
    internal static float Offset(ScrollRect? scroll) =>
        scroll != null && scroll.content != null ? Mathf.Max(0f, scroll.content.anchoredPosition.y) : 0f;

    /// <summary>Scrolls a list to an offset from its top, or as far as its rows reach.</summary>
    internal static void Restore(ScrollRect? scroll, float offset)
    {
        if (!Measure(scroll, out var content, out var viewport)) return;
        scroll!.StopMovement();
        // Set in units, not as a share of the reach: a share computed from one height and applied to another drifts.
        scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x,
            PartitionViewRefreshCoordinator.ClampScrollOffset(offset, content, viewport));
    }

    /// <summary>Scrolls like <see cref="Restore(ScrollRect,float)"/>, then just far enough to show one row whole.</summary>
    internal static void Restore(ScrollRect? scroll, float offset, float rowTop, float rowHeight)
    {
        if (!Measure(scroll, out _, out var viewport)) return;
        if (offset > rowTop) offset = rowTop;
        else if (offset + viewport < rowTop + rowHeight) offset = rowTop + rowHeight - viewport;
        Restore(scroll, offset);
    }

    // A list just built has no final size yet: its viewport gets one in the canvas layout pass, and a pass over the page
    // stops at the viewport, which has no layout group, so the rows are laid out on their own.
    private static bool Measure(ScrollRect? scroll, out float content, out float viewport)
    {
        content = viewport = 0f;
        if (scroll == null || scroll.content == null || scroll.viewport == null) return false;
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        content = scroll.content.rect.height;
        viewport = scroll.viewport.rect.height;
        return true;
    }
}
