using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Marks overlay hits that the window's polling input handlers must treat as outside the content.</summary>
internal sealed class TerminalContentInputShield : MonoBehaviour, IScrollHandler
{
    internal static bool Blocks(Transform hit) => hit.GetComponentInParent<TerminalContentInputShield>() != null;

    internal static bool IsTopmostAt(Vector2 point, CustomUIWindow? window = null, ItemMultiSelectHandler? group = null)
    {
        var events = EventSystem.current;
        if (events == null) return false;
        var hits = new List<RaycastResult>();
        events.RaycastAll(new PointerEventData(events) { position = point }, hits);
        var drag = ItemMouseDragHandler.current?.GetCurrentItem() as GameItemElement;
        var groupItems = group == null ? null : NativeTerminalDragAccess.GetGroupItems(group);
        foreach (var hit in hits)
        {
            var target = hit.gameObject.transform;
            if (drag != null && target.IsChildOf(drag.fakeMiddle.rectTransform)) continue;
            if (groupItems != null && IsGroupGhost(target, groupItems)) continue;
            return (window == null || target.IsChildOf(window.Rect)) && Blocks(target);
        }
        return false;
    }

    private static bool IsGroupGhost(Transform target, IReadOnlyList<GameItemElement> groupItems)
    {
        foreach (var item in groupItems)
            if (target.IsChildOf(item.fakeMiddle.rectTransform)) return true;
        return false;
    }

    public void OnScroll(PointerEventData eventData) => eventData.Use();
}
