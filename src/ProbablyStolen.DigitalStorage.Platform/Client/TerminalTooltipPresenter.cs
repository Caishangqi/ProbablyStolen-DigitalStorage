using System;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Routes owned control hints through the lifecycle scoped tooltip service.</summary>
internal static class TerminalTooltipPresenter
{
    private static NativeTooltipService? _service;

    internal static NativeTooltipService? Service => _service;

    internal static bool ConsumeScroll(bool altHeld, float wheelDelta, int frameId) =>
        _service?.TryConsumeScroll(altHeld, wheelDelta, frameId) == true;

    internal static void SetService(NativeTooltipService? service)
    {
        _service = service;
    }

    internal static Action<string> BindInputHint(UiInput input)
    {
        var target = input.Input.gameObject;
        var trigger = _service?.BindInputHint(target) ?? target.AddComponent<DigitalStorageTooltipTrigger>();
        return trigger.TrackInputHint();
    }

    internal static void SetButtonText(UiButton? element, string text)
    {
        if (element?.Root == null) return;
        SetText(element, text);
    }

    /// <summary>
    /// Sets the hint of a control. With the native service it uses the button tooltip, which grows to fit its widest
    /// line instead of the native tooltip's fixed maximum width, so long names and syntax lines are not wrapped.
    /// </summary>
    internal static void SetText(UiControl? element, string text)
    {
        if (element?.Root == null) return;
        if (_service != null)
        {
            _service.SetButtonTooltip(element, text);
            return;
        }

        var trigger = element.Root.GetComponent<CustomUITooltipTrigger>();
        if (string.IsNullOrEmpty(text))
        {
            if (trigger != null)
            {
                CustomUIManager.Instance?.HideTooltip(trigger);
                trigger.tooltipText = string.Empty;
            }
            foreach (var owned in element.Root.GetComponents<DigitalStorageTooltipTrigger>())
                UnityEngine.Object.Destroy(owned);
            return;
        }
        if (trigger != null && !string.Equals(trigger.tooltipText, text, StringComparison.Ordinal))
            CustomUIManager.Instance?.HideTooltip(trigger);
        trigger ??= element.Root.AddComponent<CustomUITooltipTrigger>();
        trigger.tooltipText = text;
        if (element.TooltipText != null) element.TooltipText.raycastTarget = true;
        var image = element.Root.GetComponentInChildren<Image>(true);
        if (image != null) image.raycastTarget = true;
    }
}
