using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>
/// Dims the item slots of a terminal whose network is offline and names the reason in their middle. It does not take
/// the pointer, so the search, the dock and drop refusals keep working above it.
/// </summary>
internal sealed class TerminalOfflineOverlay
{
    private static readonly Color Dim = new(0f, 0f, 0f, 0.25f);
    private static readonly Color ReasonColor = new(0.86f, 0.32f, 0.32f, 1f);
    private readonly Image _backdrop;
    private readonly CustomUIElement _reason;

    internal TerminalOfflineOverlay(RectTransform slots, CustomUIWindow window)
    {
        _backdrop = new GameObject("terminal_offline", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        _backdrop.transform.SetParent(slots, false);
        _backdrop.color = Dim;
        _backdrop.raycastTarget = false;
        _backdrop.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Stretch(_backdrop.rectTransform, Vector2.zero, Vector2.one);
        var builder = new CustomUIBuilder(CustomUIManager.Instance, window, _backdrop.rectTransform);
        builder.AddLabel(string.Empty);
        _reason = builder.Last;
        _reason.root.AddComponent<LayoutElement>().ignoreLayout = true;
        Stretch(_reason.Rect, new Vector2(0.05f, 0f), new Vector2(0.95f, 1f));
        if (_reason.text != null)
        {
            _reason.text.alignment = TextAlignmentOptions.Center;
            _reason.text.color = ReasonColor;
            _reason.text.enableWordWrapping = true;
            _reason.text.raycastTarget = false;
        }

        _backdrop.gameObject.SetActive(false);
    }

    /// <summary>Shows the overlay above the slots with <paramref name="reason"/>.</summary>
    internal void Show(string reason)
    {
        _reason.SetText(reason);
        _backdrop.transform.SetAsLastSibling();
        _backdrop.gameObject.SetActive(true);
    }

    internal void Hide() => _backdrop.gameObject.SetActive(false);

    private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
