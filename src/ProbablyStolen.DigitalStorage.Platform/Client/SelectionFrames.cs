using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Keeps clicked buttons from holding the event system's selection. A selected button draws its selected tint as a
/// white frame and keeps keyboard focus; native windows show neither after a click.
/// </summary>
internal static class SelectionFrames
{
    /// <summary>Removes selection frames and keyboard navigation from every button under a root; inputs keep theirs.</summary>
    internal static void Strip(Transform root)
    {
        if (root == null) return;
        foreach (var selectable in root.GetComponentsInChildren<Selectable>(true))
        {
            if (selectable is TMP_InputField or InputField) continue;
            selectable.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = selectable.colors;
            colors.selectedColor = colors.normalColor;
            selectable.colors = colors;
            if (selectable.GetComponent<ReleaseSelection>() == null) selectable.gameObject.AddComponent<ReleaseSelection>();
        }
    }

    private sealed class ReleaseSelection : MonoBehaviour, IPointerUpHandler
    {
        public void OnPointerUp(PointerEventData eventData)
        {
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject)
                EventSystem.current.SetSelectedGameObject(null);
        }
    }
}
