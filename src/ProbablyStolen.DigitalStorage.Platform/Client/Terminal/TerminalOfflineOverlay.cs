using System;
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
    private readonly UiText _reason;

    internal TerminalOfflineOverlay(RectTransform slots, CustomUIWindow window)
    {
        _backdrop = UiComponentFactory.CreateImage("terminal_offline").Image;
        _backdrop.transform.SetParent(slots, false);
        _backdrop.color = Dim;
        _backdrop.raycastTarget = false;
        _backdrop.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Stretch(_backdrop.rectTransform, Vector2.zero, Vector2.one);
        var reason = new UiComponentFactory().CreateText(_backdrop.rectTransform, string.Empty, "terminal_offline_reason");
        if (reason.Value == null) throw new InvalidOperationException(reason.Error!.Message);
        _reason = reason.Value;
        _reason.Root.AddComponent<LayoutElement>().ignoreLayout = true;
        Stretch((RectTransform)_reason.Root.transform, new Vector2(0.05f, 0f), new Vector2(0.95f, 1f));
        _reason.Text.alignment = TextAlignmentOptions.Center;
        _reason.Text.color = ReasonColor;
        _reason.Text.enableWordWrapping = true;
        _reason.Text.raycastTarget = false;

        _backdrop.gameObject.SetActive(false);
    }

    /// <summary>Shows the overlay above the slots with <paramref name="reason"/>.</summary>
    internal void Show(string reason)
    {
        _reason.Text.text = reason;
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
