using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Drag;

/// <summary>What lies under the pointer for a drop from a mod window.</summary>
internal enum PointerElementHit
{
    /// <summary>Nothing raycastable is under the pointer.</summary>
    None,
    /// <summary>The topmost hit is the dragging window itself or something that is not a native element.</summary>
    Blocked,
    /// <summary>The topmost hit belongs to a native element.</summary>
    Element,
}

/// <summary>
/// Finds the native element under the pointer the way the game picks a drop target: the first raycast hit decides,
/// past the drag ghost and the selection frame, and a hit on the dragging window itself blocks the drop.
/// </summary>
internal static class PointerElementResolver
{
    /// <summary>Resolves the element under a screen point.</summary>
    /// <param name="pointer">The screen point.</param>
    /// <param name="ownWindow">The root of the window the drag started in.</param>
    /// <param name="ghost">The drag ghost, skipped by the raycast.</param>
    /// <param name="band">The selection frame, skipped by the raycast.</param>
    /// <param name="element">The nearest semantic element of the hit, which may be null for a bare render.</param>
    internal static PointerElementHit Resolve(PointerPoint pointer, Transform? ownWindow, Transform? ghost, Transform? band,
        out PixelElement? element)
    {
        element = null;
        if (!pointer.IsValid || EventSystem.current == null) return PointerElementHit.Blocked;
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current)
        {
            position = new Vector2(pointer.X, pointer.Y)
        }, hits);
        foreach (var hit in hits)
        {
            if (hit.gameObject == null) return PointerElementHit.Blocked;
            var transform = hit.gameObject.transform;
            if (Within(transform, ghost) || Within(transform, band)) continue;
            if (Within(transform, ownWindow)) return PointerElementHit.Blocked;
            var render = hit.gameObject.GetComponent<TreeNodeRender>();
            if (render == null) return PointerElementHit.Blocked;
            element = render.FindParentElement();
            return PointerElementHit.Element;
        }

        return PointerElementHit.None;
    }

    private static bool Within(Transform child, Transform? root) =>
        root != null && (child == root || child.IsChildOf(root));
}
