using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Shows the release result using a separate native frame while item hover resumes.</summary>
internal sealed class TerminalDropNotice : MonoBehaviour
{
    private static TerminalDropNotice? _active;
    private PixelWindow? _window;
    private float _expires;

    internal static void Show(RichText hint)
    {
        if (OverlayHandler.current?.GetTooltipWindow()?.rectTransform.parent is not RectTransform parent ||
            parent.GetComponentInParent<Canvas>()?.rootCanvas is not { } canvas) return;
        if (_active != null) _active.Close();
        var window = new PixelWindow();
        try
        {
            var root = window.handler.gameObject;
            root.name = "Digital Storage Drop Notice";
            window.rectTransform.SetParent(parent, false);
            root.AddComponent<CanvasGroup>().blocksRaycasts = false;
            var text = new RichTextElement(hasRaycast: false);
            text.SetPadding(8, 8, 8, 8);
            text.SetRichText(hint, 60);
            window.Attach(text);
            window.Validate();
            var bounds = canvas.pixelRect;
            var abovePointer = Input.mousePosition.y < bounds.center.y;
            // Put the notice across the viewport from the normal hover tooltip and use native window clamping.
            var edge = new Vector2(bounds.center.x, abovePointer ? bounds.yMax : bounds.yMin);
            var inset = abovePointer ? -16f : window.heightPixels + 16f;
            window.Show(edge, new Vector2(-window.widthPixels / 2f, inset));
            window.ToFront(force: true);
            // It has no actions and must not enter the native window-back order.
            WindowsHandler.TryRemoveWindow(window);
            var notice = root.AddComponent<TerminalDropNotice>();
            notice._window = window;
            notice._expires = Time.unscaledTime + 3f;
            _active = notice;
        }
        catch
        {
            window.Destroy();
            throw;
        }
    }

    private void Update()
    {
        if (Time.unscaledTime >= _expires) Close();
    }

    private void OnDisable() => Close();

    private void Close()
    {
        var window = _window;
        _window = null;
        if (ReferenceEquals(_active, this)) _active = null;
        window?.Destroy();
    }
}
