using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Prevents native marquee selection from starting on this UI subtree.</summary>
internal sealed class NativeMarqueeBlocker : MonoBehaviour
{
    private static readonly List<RaycastResult> Hits = new();

    internal static bool BlocksStart(Vector2 position)
    {
        var events = EventSystem.current;
        if (events == null) return false;
        Hits.Clear();
        events.RaycastAll(new PointerEventData(events) { position = position }, Hits);
        var target = Hits.Count > 0 ? Hits[0].gameObject : null;
        Hits.Clear();
        return target != null && target.GetComponentInParent<NativeMarqueeBlocker>() is { isActiveAndEnabled: true };
    }
}
