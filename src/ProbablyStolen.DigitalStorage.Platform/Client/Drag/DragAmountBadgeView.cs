using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Client.Ui.Animation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Drag;

internal sealed class DragAmountBadgeView : IDisposable
{
    private readonly Func<DragAmountBadgeStyle> _readStyle;
    private readonly SlotMetrics _slots;
    private readonly RectTransform _parent;
    private readonly RectTransform _root;
    private readonly Image _background;
    private readonly TextMeshProUGUI _label;
    private readonly Material? _outlineMaterial;
    private readonly float _verticalClearance;
    private readonly Vector2 _padding;
    private ScalePulse? _pulse;
    private float _peakScale;
    private float _offsetX;
    private float _offsetY;
    private string? _amount;
    private bool _onLeft;

    internal DragAmountBadgeView(RectTransform parent, SlotMetrics slots, Func<DragAmountBadgeStyle> readStyle)
    {
        _parent = parent;
        _slots = slots;
        _readStyle = readStyle ?? throw new ArgumentNullException(nameof(readStyle));
        _verticalClearance = slots.SlotPixels / 2f + slots.Scaled(4);
        _padding = new Vector2(slots.Scaled(8), slots.Scaled(4));

        _background = new GameObject("drag_amount_badge", typeof(RectTransform)).AddComponent<Image>();
        _background.raycastTarget = false;
        _root = _background.rectTransform;
        _root.SetParent(parent, false);
        _root.pivot = Vector2.zero;
        _root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

        _label = new GameObject("count", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        _label.rectTransform.SetParent(_root, false);
        _label.rectTransform.anchorMin = _label.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        _label.rectTransform.anchoredPosition = Vector2.zero;
        _label.alignment = TextAlignmentOptions.Center;
        _label.fontStyle = FontStyles.Bold;
        _label.enableWordWrapping = false;
        _label.richText = false;
        _label.raycastTarget = false;

        var fontMaterial = _label.fontSharedMaterial;
        if (fontMaterial != null && fontMaterial.HasProperty(ShaderUtilities.ID_OutlineWidth)
            && fontMaterial.HasProperty(ShaderUtilities.ID_OutlineColor))
        {
            // The outline setters create a private material that the view releases on disposal.
            _label.outlineWidth = 0.14f;
            _label.outlineColor = new Color32(20, 22, 27, 255);
            _outlineMaterial = _label.fontMaterial;
        }
        _root.gameObject.SetActive(false);
    }

    internal void Show(string amount, PointerPoint pointer, Camera? camera, double now)
    {
        if (_amount == null) ApplyStyle(_readStyle());
        if (!string.Equals(_amount, amount, StringComparison.Ordinal))
        {
            if (_amount != null) _pulse?.Trigger(now);
            _amount = amount;
            _label.text = amount;
            _label.rectTransform.sizeDelta = _label.GetPreferredValues(amount);
            // Reserve the full pulse size so the background and edge placement stay still during the animation.
            _root.sizeDelta = _label.rectTransform.sizeDelta * _peakScale + _padding;
        }

        var origin = RectTransformUtility.WorldToScreenPoint(camera, _parent.TransformPoint(Vector3.zero));
        var unit = RectTransformUtility.WorldToScreenPoint(camera, _parent.TransformPoint(new Vector3(1f, 1f, 0f)));
        var scale = new Vector2(Mathf.Abs(unit.x - origin.x), Mathf.Abs(unit.y - origin.y));
        var viewport = ScreenBounds(Screen.safeArea);
        // The game can render the window camera into a letterboxed region of the display.
        if (camera != null) viewport = DragAmountBadgeLayout.ClipToCanvas(viewport, ScreenBounds(camera.pixelRect));
        if (!viewport.HasArea)
        {
            _root.gameObject.SetActive(false);
            return;
        }

        var width = _root.sizeDelta.x * scale.x;
        var height = _root.sizeDelta.y * scale.y;
        var fit = Mathf.Min(1f, Mathf.Min((viewport.MaxX - viewport.MinX) / width,
            (viewport.MaxY - viewport.MinY) / height));
        if (_root.localScale.x != fit) _root.localScale = Vector3.one * fit;
        var (position, onLeft) = DragAmountBadgeLayout.Place(pointer, viewport, _offsetX * scale.x,
            _offsetY * scale.y, _verticalClearance * scale.y, _padding.x * scale.x, width * fit, height * fit, _onLeft);
        _onLeft = onLeft;
        if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(_parent, new Vector2(position.X, position.Y),
                camera, out var world))
        {
            _root.gameObject.SetActive(false);
            return;
        }

        _root.position = world;
        _root.SetAsLastSibling();
        _root.gameObject.SetActive(true);
        Tick(now);
    }

    internal void Tick(double now)
    {
        if (_amount == null) return;
        var scale = _pulse?.Sample(now) ?? 1f;
        if (_label.rectTransform.localScale.x != scale) _label.rectTransform.localScale = Vector3.one * scale;
    }

    internal void Hide()
    {
        _root.gameObject.SetActive(false);
        _amount = null;
        _onLeft = false;
        _pulse = null;
    }

    public void Dispose()
    {
        UnityEngine.Object.Destroy(_root.gameObject);
        if (_outlineMaterial != null) UnityEngine.Object.Destroy(_outlineMaterial);
    }

    private void ApplyStyle(DragAmountBadgeStyle style)
    {
        _offsetX = _slots.Scaled(style.OffsetX);
        _offsetY = _slots.Scaled(style.OffsetY);
        _label.fontSize = _slots.BadgeFontSize * style.FontScale;
        _label.color = ToColor(style.TextRgba);
        _background.color = ToColor(style.BackgroundRgba);
        _peakScale = style.PeakScale;
        _pulse = _peakScale > 1f ? new ScalePulse(0.14, _peakScale) : null;
    }

    private static Color32 ToColor(uint rgba) => new((byte)(rgba >> 24), (byte)(rgba >> 16),
        (byte)(rgba >> 8), (byte)rgba);

    private static PointerRectangle ScreenBounds(Rect area) => new(area.xMin, area.yMin, area.xMax, area.yMax);
}
