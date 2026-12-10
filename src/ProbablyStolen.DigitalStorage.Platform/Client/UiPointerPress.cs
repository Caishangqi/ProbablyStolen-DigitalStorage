using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Tracks where a mouse press started, even if the pointer moves outside the control before release.</summary>
internal sealed class UiPointerPress : MonoBehaviour
{
    private readonly Transform?[] _pressed = new Transform?[3];
    private readonly List<RaycastResult> _hits = new();
    private int _frame = -1;

    internal static UiPointerPress Attach(GameObject owner) =>
        owner.GetComponent<UiPointerPress>() ?? owner.AddComponent<UiPointerPress>();

    internal bool Blocks(RectTransform subtree)
    {
        Update();
        foreach (var target in _pressed)
            if (target != null && target.IsChildOf(subtree)) return true;
        return false;
    }

    internal static bool HasFocusedInput(RectTransform subtree)
    {
        var selected = EventSystem.current?.currentSelectedGameObject;
        return selected != null && selected.transform.IsChildOf(subtree) &&
            selected.GetComponent<TMP_InputField>() is { isFocused: true };
    }

    private void Update()
    {
        if (_frame == Time.frameCount) return;
        _frame = Time.frameCount;
        for (var button = 0; button < _pressed.Length; button++)
        {
            if (Input.GetMouseButtonDown(button) && EventSystem.current is { } events && events != null)
            {
                _hits.Clear();
                events.RaycastAll(new PointerEventData(events) { position = Input.mousePosition }, _hits);
                var hit = _hits.Count == 0 ? null : _hits[0].gameObject;
                var target = hit != null ? hit.transform : null;
                _pressed[button] = target != null && target.IsChildOf(transform) ? target : null;
            }
            else if (!Input.GetMouseButton(button) && !Input.GetMouseButtonUp(button)) _pressed[button] = null;
        }
    }
}
