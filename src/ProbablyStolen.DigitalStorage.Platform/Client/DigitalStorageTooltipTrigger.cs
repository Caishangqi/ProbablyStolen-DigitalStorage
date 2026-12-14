using System;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class DigitalStorageTooltipTrigger : CustomUITooltipTrigger, IPointerEnterHandler, IPointerExitHandler
{
    private NativeTooltipService? _buttonService;
    private CustomUIManager? _nativeFallback;
    private bool _tracksInputHover;
    private bool _inputHovered;

    internal bool IsButton => _buttonService != null;

    internal void UseButtonTooltip(NativeTooltipService service) => _buttonService = service;

    internal Action<string> TrackInputHint()
    {
        _tracksInputHover = true;
        return SetInputHint;
    }

    void IPointerEnterHandler.OnPointerEnter(PointerEventData eventData)
    {
        if (_tracksInputHover)
        {
            _inputHovered = true;
            ShowInputHint();
            return;
        }
        if (_buttonService != null)
        {
            HideNativeFallback();
            if (string.IsNullOrEmpty(tooltipText) || _buttonService.TryShowButtonTooltip(this)) return;
            _nativeFallback = CustomUIManager.Instance;
        }
        base.OnPointerEnter(eventData);
    }

    void IPointerExitHandler.OnPointerExit(PointerEventData eventData)
    {
        _inputHovered = false;
        if (_buttonService == null && !_tracksInputHover)
            base.OnPointerExit(eventData);
        else
            HideButtonTooltip();
    }

    private void OnDisable()
    {
        _inputHovered = false;
        if (_buttonService == null && !_tracksInputHover)
            CustomUIManager.Instance?.HideTooltip(this);
        else
            HideButtonTooltip();
    }

    private void SetInputHint(string text)
    {
        if (this == null || tooltipText == text) return;
        tooltipText = text;
        if (_inputHovered && isActiveAndEnabled) ShowInputHint();
    }

    private void ShowInputHint()
    {
        if (string.IsNullOrEmpty(tooltipText))
        {
            HideButtonTooltip();
            return;
        }
        HideNativeFallback();
        if (_buttonService?.TryShowButtonTooltip(this) == true) return;
        _nativeFallback = CustomUIManager.Instance;
        _nativeFallback?.ShowTooltip(tooltipText, this);
    }

    private void HideButtonTooltip()
    {
        _buttonService?.HideButtonTooltip(this);
        HideNativeFallback();
    }

    private void HideNativeFallback()
    {
        var manager = _nativeFallback;
        _nativeFallback = null;
        if (manager != null && this != null) manager.HideTooltip(this);
    }
}
