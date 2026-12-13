using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>
/// Makes a button act only after the primary button is held on it for a while, filling a bar across the button as it
/// goes. Releasing or leaving early starts over, so a stray click never confirms.
/// </summary>
internal sealed class HoldToConfirm : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
{
    private static readonly Color Fill = new(0.86f, 0.32f, 0.32f, 0.55f);
    private float _seconds;
    private Action? _confirm;
    private RectTransform? _bar;
    private float _held = -1f;

    internal void Initialize(float seconds, Action confirm)
    {
        _seconds = seconds > 0f ? seconds : throw new ArgumentOutOfRangeException(nameof(seconds));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        var bar = UiComponentFactory.CreateImage("hold_progress").Image;
        bar.transform.SetParent(transform, false);
        bar.color = Fill;
        bar.raycastTarget = false;
        bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        _bar = bar.rectTransform;
        _bar.anchorMin = Vector2.zero;
        _bar.offsetMin = _bar.offsetMax = Vector2.zero;
        Show(0f);
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && IsInteractable()) _held = 0f;
    }

    public void OnPointerUp(PointerEventData eventData) => Cancel();

    public void OnPointerExit(PointerEventData eventData) => Cancel();

    private void Update()
    {
        if (_held < 0f) return;
        if (!IsInteractable())
        {
            Cancel();
            return;
        }

        _held += Time.unscaledDeltaTime;
        if (_held < _seconds)
        {
            Show(_held / _seconds);
            return;
        }

        Cancel();
        _confirm?.Invoke();
    }

    private bool IsInteractable() => GetComponent<Selectable>() is not { } selectable || selectable.IsInteractable();

    private void Cancel()
    {
        _held = -1f;
        Show(0f);
    }

    private void Show(float progress)
    {
        if (_bar == null) return;
        _bar.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        _bar.gameObject.SetActive(progress > 0f);
    }
}
