using UnityEngine;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Fits and positions a window on the native window layer inside the actual game viewport, and removes its viewport
/// with it; attached by <see cref="NativeWindowLayer.Attach"/>.
/// </summary>
internal sealed class NativeWindowSizer : MonoBehaviour
{
    private TerminalDiagnostics? _diagnostics;
    private RectTransform? _viewport;
    private int _width = -1;
    private int _height = -1;
    private int _x = -1;
    private int _y = -1;
    private float _canvasScale = -1;
    private float _leftExtent;
    private float _rightExtent;

    internal void Initialize(RectTransform viewport, TerminalDiagnostics? diagnostics, float leftExtent = 0f,
        float rightExtent = 0f)
    {
        _viewport = viewport;
        _diagnostics = diagnostics;
        SetDockExtents(leftExtent, rightExtent);
        Apply();
    }

    internal void SetDockExtents(float left, float right)
    {
        _leftExtent = Mathf.Max(0f, left);
        _rightExtent = Mathf.Max(0f, right);
    }

    private void LateUpdate() => Apply();

    internal void Apply()
    {
        if (_viewport == null || _viewport.parent is not RectTransform parent || transform is not RectTransform window)
        {
            return;
        }

        var canvas = GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var canvasScale = canvas == null ? 1f : canvas.scaleFactor;
        var width = LetterboxManager.GameAreaWidth;
        var height = LetterboxManager.GameAreaHeight;
        var x = LetterboxManager.GameAreaX;
        var y = LetterboxManager.GameAreaY;
        if (width <= 0 || height <= 0 ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, new Vector2(x, y), camera, out var minimum) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, new Vector2(x + width, y + height), camera, out var maximum))
        {
            return;
        }

        // Keep the complete design footprint at native scale. If it exceeds the game viewport, centering exposes as much
        // of the window as possible; the viewport/screen edge clips the remainder rather than shrinking controls.
        _viewport.localPosition = new Vector3((minimum.x + maximum.x) / 2f, (minimum.y + maximum.y) / 2f, 0f);
        _viewport.sizeDelta = new Vector2(Mathf.Abs(maximum.x - minimum.x), Mathf.Abs(maximum.y - minimum.y));
        // The complete frame, internal category column and external docks define the footprint for positioning.
        // If it exceeds the viewport, the clamp centres it at native scale and the screen edge crops the remainder.
        var designWidth = Mathf.RoundToInt(window.rect.width + _leftExtent + _rightExtent);
        var designHeight = Mathf.RoundToInt(window.rect.height);
        window.localScale = new Vector3(TerminalWindowMetrics.NativeScale, TerminalWindowMetrics.NativeScale, 1f);
        var position = window.anchoredPosition;
        var shift = (_leftExtent - _rightExtent) * TerminalWindowMetrics.NativeScale / 2f;
        window.anchoredPosition = new Vector2(
            TerminalWindowMetrics.GetClampedOffset(position.x - shift, _viewport.rect.width,
                designWidth * TerminalWindowMetrics.NativeScale) + shift,
            TerminalWindowMetrics.GetClampedOffset(position.y, _viewport.rect.height,
                designHeight * TerminalWindowMetrics.NativeScale));
        if (_width == width && _height == height && _x == x && _y == y && _canvasScale == canvasScale)
        {
            return;
        }
        _width = width;
        _height = height;
        _x = x;
        _y = y;
        _canvasScale = canvasScale;
        _diagnostics?.Record("window_size",
            $"design={designWidth}x{designHeight} local_scale={TerminalWindowMetrics.NativeScale:0.###} canvas_scale={canvasScale:0.###} viewport={width}x{height}");
        _diagnostics?.Record("window_position",
            $"viewport_origin={x},{y} viewport_local={_viewport.rect.width:0.##}x{_viewport.rect.height:0.##} offset={window.anchoredPosition.x:0.##},{window.anchoredPosition.y:0.##} clamped=true");
    }

    private void OnDestroy()
    {
        if (_viewport != null)
        {
            Destroy(_viewport.gameObject);
        }
    }
}
